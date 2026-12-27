using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// A normalized, already-authenticated artifact-ready notice. The HTTP adapter must
/// pass the exact received UTF-8 request body; the ledger computes and retains its digest.
/// This record intentionally contains no URL, credential, or artifact bytes.
/// </summary>
public sealed record CiAiArtifactReadyNotice(
    string SenderIdentity,
    string NoticeId,
    string IdempotencyKey,
    string PayloadUtf8)
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>
    /// Decodes the exact received request bytes without replacement fallback. HTTP
    /// adapters should use this factory so invalid UTF-8 is rejected before receipt.
    /// </summary>
    public static CiAiArtifactReadyNotice FromUtf8Bytes(
        string senderIdentity,
        string noticeId,
        string idempotencyKey,
        ReadOnlySpan<byte> payloadBytes)
    {
        if (payloadBytes.IsEmpty || payloadBytes.Length > 64 * 1024)
            throw new ArgumentException("The exact UTF-8 notice body must be non-empty and no larger than 64 KiB.", nameof(payloadBytes));

        string payload;
        try
        {
            payload = StrictUtf8.GetString(payloadBytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new ArgumentException("The exact notice body must contain valid UTF-8.", nameof(payloadBytes), exception);
        }

        return new CiAiArtifactReadyNotice(senderIdentity, noticeId, idempotencyKey, payload);
    }

    public string PayloadSha256 => Convert.ToHexString(SHA256.HashData(StrictUtf8.GetBytes(PayloadUtf8 ?? string.Empty))).ToLowerInvariant();

    public CiAiArtifactReadyNotice Validate()
    {
        ValidateText(SenderIdentity, 128, nameof(SenderIdentity));
        ValidateText(NoticeId, 128, nameof(NoticeId));
        ValidateText(IdempotencyKey, 128, nameof(IdempotencyKey));
        if (string.IsNullOrEmpty(PayloadUtf8))
            throw new ArgumentException("The exact UTF-8 notice body must be non-empty and no larger than 64 KiB.", nameof(PayloadUtf8));

        int payloadByteCount;
        try
        {
            payloadByteCount = StrictUtf8.GetByteCount(PayloadUtf8);
        }
        catch (EncoderFallbackException exception)
        {
            throw new ArgumentException("The exact notice body must be representable as valid UTF-8.", nameof(PayloadUtf8), exception);
        }

        if (payloadByteCount > 64 * 1024)
            throw new ArgumentException("The exact UTF-8 notice body must be non-empty and no larger than 64 KiB.", nameof(PayloadUtf8));
        try
        {
            using var document = JsonDocument.Parse(PayloadUtf8);
            var root = document.RootElement;
            RejectDuplicateProperties(root);
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("noticeId", out var noticeId) ||
                noticeId.ValueKind != JsonValueKind.String ||
                !string.Equals(noticeId.GetString(), NoticeId, StringComparison.Ordinal) ||
                !root.TryGetProperty("manifest", out var manifest) || manifest.ValueKind != JsonValueKind.Object ||
                !manifest.TryGetProperty("idempotencyKey", out var idempotencyKey) ||
                idempotencyKey.ValueKind != JsonValueKind.String ||
                !string.Equals(idempotencyKey.GetString(), IdempotencyKey, StringComparison.Ordinal))
                throw new ArgumentException("The exact notice body must bind noticeId and manifest.idempotencyKey to the normalized receipt identity.", nameof(PayloadUtf8));
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The exact notice body must be valid UTF-8 JSON.", nameof(PayloadUtf8), exception);
        }
        return this;
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                        throw new ArgumentException("The exact notice body must not contain duplicate JSON property names.", nameof(PayloadUtf8));
                    RejectDuplicateProperties(property.Value);
                }
                break;
            }
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    RejectDuplicateProperties(item);
                break;
        }
    }

    private static void ValidateText(string value, int maximumLength, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength ||
            value.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new ArgumentException("Notice identity fields must be bounded, non-empty, and contain no whitespace or control characters.", name);
    }
}

public enum CiAiArtifactNoticeReceiptOutcome
{
    Accepted,
    Duplicate,
    Conflict
}

public sealed record CiAiArtifactNoticeReceipt(
    int SchemaVersion,
    string ReceiptId,
    string SenderIdentity,
    string NoticeId,
    string IdempotencyKey,
    string PayloadSha256,
    string PayloadUtf8,
    DateTimeOffset AcceptedAt)
{
    public const int CurrentSchemaVersion = 1;
}

/// <summary>
/// Append-only durable receipt ledger for authenticated and normalized ready notices.
/// It persists before returning Accepted and returns the original receipt for exact
/// idempotent retries. This implementation is single-process; it is not a distributed
/// or cross-process ingress lock.
/// </summary>
public sealed class JsonlCiAiArtifactNoticeReceiptLedger
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<string, CiAiArtifactNoticeReceipt> _bySenderAndKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CiAiArtifactNoticeReceipt> _bySenderAndNotice = new(StringComparer.Ordinal);

    public JsonlCiAiArtifactNoticeReceiptLedger(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
            Replay();
    }

    public (CiAiArtifactNoticeReceiptOutcome Outcome, CiAiArtifactNoticeReceipt Receipt) Accept(
        CiAiArtifactReadyNotice notice, DateTimeOffset acceptedAt)
    {
        ArgumentNullException.ThrowIfNull(notice);
        notice.Validate();
        if (acceptedAt == default)
            throw new ArgumentException("A receipt acceptance timestamp is required.", nameof(acceptedAt));

        lock (_gate)
        {
            var key = Scope(notice.SenderIdentity, notice.IdempotencyKey);
            var noticeKey = Scope(notice.SenderIdentity, notice.NoticeId);

            if (_bySenderAndKey.TryGetValue(key, out var existingByKey))
            {
                if (!string.Equals(existingByKey.PayloadSha256, notice.PayloadSha256, StringComparison.OrdinalIgnoreCase))
                    return (CiAiArtifactNoticeReceiptOutcome.Conflict, existingByKey);
                if (_bySenderAndNotice.TryGetValue(noticeKey, out var existingByNotice) &&
                    existingByNotice != existingByKey)
                    return (CiAiArtifactNoticeReceiptOutcome.Conflict, existingByKey);
                return (CiAiArtifactNoticeReceiptOutcome.Duplicate, existingByKey);
            }

            if (_bySenderAndNotice.TryGetValue(noticeKey, out var existingByNoticeId))
                return (CiAiArtifactNoticeReceiptOutcome.Conflict, existingByNoticeId);

            var receipt = new CiAiArtifactNoticeReceipt(
                CiAiArtifactNoticeReceipt.CurrentSchemaVersion,
                Guid.NewGuid().ToString("N"),
                notice.SenderIdentity,
                notice.NoticeId,
                notice.IdempotencyKey,
                notice.PayloadSha256,
                notice.PayloadUtf8,
                acceptedAt);
            ValidateReceipt(receipt);
            WriteLine(receipt);
            _bySenderAndKey.Add(key, receipt);
            _bySenderAndNotice.Add(noticeKey, receipt);
            return (CiAiArtifactNoticeReceiptOutcome.Accepted, receipt);
        }
    }

    public IReadOnlyList<CiAiArtifactNoticeReceipt> GetAll()
    {
        lock (_gate)
            return Array.AsReadOnly(_bySenderAndKey.Values
                .OrderBy(receipt => receipt.AcceptedAt)
                .ThenBy(receipt => receipt.ReceiptId, StringComparer.Ordinal)
                .ToArray());
    }

    private void Replay()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 0)
        {
            stream.Position = stream.Length - 1;
            if (stream.ReadByte() != 10)
                throw new InvalidDataException("CiAi ingress receipt ledger has an incomplete final record; refusing to discard receipt history.");
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        var lineNumber = 0;
        while (true)
        {
            string? line;
            try
            {
                line = reader.ReadLine();
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException(
                    $"CiAi ingress receipt ledger contains invalid UTF-8 at line {lineNumber + 1}.", exception);
            }

            if (line is null)
                break;
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
                throw new InvalidDataException($"CiAi ingress receipt ledger contains an empty record at line {lineNumber}.");

            CiAiArtifactNoticeReceipt receipt;
            try
            {
                using var document = JsonDocument.Parse(line);
                RejectDuplicateProperties(document.RootElement, lineNumber);
                ValidateEnvelopeProperties(document.RootElement, lineNumber);
                receipt = document.RootElement.Deserialize<CiAiArtifactNoticeReceipt>(JsonOptions)
                    ?? throw new InvalidDataException($"CiAi ingress receipt record {lineNumber} is null.");
                ValidateReceipt(receipt);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException)
            {
                throw new InvalidDataException($"CiAi ingress receipt record {lineNumber} is invalid.", exception);
            }

            var key = Scope(receipt.SenderIdentity, receipt.IdempotencyKey);
            var noticeKey = Scope(receipt.SenderIdentity, receipt.NoticeId);
            if (_bySenderAndKey.ContainsKey(key) || _bySenderAndNotice.ContainsKey(noticeKey) ||
                _bySenderAndKey.Values.Any(existing => existing.ReceiptId == receipt.ReceiptId))
                throw new InvalidDataException($"CiAi ingress receipt history contains a duplicate identity at line {lineNumber}.");
            _bySenderAndKey.Add(key, receipt);
            _bySenderAndNotice.Add(noticeKey, receipt);
        }
    }

    private static void RejectDuplicateProperties(JsonElement element, int lineNumber)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                // JsonSerializerDefaults.Web is case-insensitive. Reject aliases such
                // as "schemaVersion" + "SchemaVersion" before deserialization can
                // silently let the later property overwrite the earlier one.
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                        throw new InvalidDataException(
                            $"CiAi ingress receipt record {lineNumber} contains duplicate JSON property '{property.Name}'.");
                    RejectDuplicateProperties(property.Value, lineNumber);
                }
                break;
            }
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    RejectDuplicateProperties(item, lineNumber);
                break;
        }
    }

    private static void ValidateEnvelopeProperties(JsonElement root, int lineNumber)
    {
        string[] expected =
        [
            "schemaVersion", "receiptId", "senderIdentity", "noticeId",
            "idempotencyKey", "payloadSha256", "payloadUtf8", "acceptedAt"
        ];

        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"CiAi ingress receipt record {lineNumber} must be a JSON object.");

        var actual = root.EnumerateObject().Select(property => property.Name).ToArray();
        if (actual.Length != expected.Length ||
            actual.Any(name => !expected.Contains(name, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException(
                $"CiAi ingress receipt record {lineNumber} does not match the exact v1 envelope property set.");
    }

    private void WriteLine(CiAiArtifactNoticeReceipt receipt)
    {
        var json = JsonSerializer.Serialize(receipt, JsonOptions);
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    private static void ValidateReceipt(CiAiArtifactNoticeReceipt receipt)
    {
        if (receipt.SchemaVersion != CiAiArtifactNoticeReceipt.CurrentSchemaVersion ||
            string.IsNullOrWhiteSpace(receipt.ReceiptId) || receipt.ReceiptId.Length != 32 ||
            !Guid.TryParseExact(receipt.ReceiptId, "N", out _) ||
            receipt.AcceptedAt == default)
            throw new ArgumentException("Ingress receipt schema, identifier, or timestamp is invalid.");
        new CiAiArtifactReadyNotice(receipt.SenderIdentity, receipt.NoticeId,
            receipt.IdempotencyKey, receipt.PayloadUtf8).Validate();
        if (!string.Equals(receipt.PayloadSha256, new CiAiArtifactReadyNotice(receipt.SenderIdentity,
            receipt.NoticeId, receipt.IdempotencyKey, receipt.PayloadUtf8).PayloadSha256, StringComparison.Ordinal))
            throw new ArgumentException("Ingress receipt payload digest does not match its exact stored bytes.");
    }

    private static string Scope(string sender, string identity) => sender + "\0" + identity;
}
