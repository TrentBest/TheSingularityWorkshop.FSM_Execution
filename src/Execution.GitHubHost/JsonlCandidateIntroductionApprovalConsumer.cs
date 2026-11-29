using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace TheSingularityWorkshop.Execution.GitHubHost;

/// <summary>
/// Receipt details returned only after the trusted host authority has authenticated the
/// human approval and verified its exact candidate, manifest, path scope, operation, and expiry.
/// </summary>
public sealed record VerifiedCandidateIntroductionApproval(
    string ReceiptId,
    string CandidateId,
    string RequestDigest,
    string Approver,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt);

/// <summary>
/// Trusted adapter over the authoritative human-approval store. Implementations load the
/// approved candidate/receipt, verify its signature and authenticated approver, compare
/// CandidateId/repository/base/manifest/operation/AllowedPaths, and enforce expiry.
/// </summary>
public interface ICandidateIntroductionApprovalReceiptAuthority
{
    ValueTask<VerifiedCandidateIntroductionApproval> ValidateAsync(
        CandidateIntroductionApprovalRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}

/// <summary>A consumed approval whose resulting commit still requires explicit reconciliation.</summary>
public sealed record PendingCandidateIntroductionOutcome(
    string ReceiptId, string CandidateId, string RequestDigest, DateTimeOffset ConsumedAt);

/// <summary>
/// Single-host append-only consumption ledger. It is deliberately not an approval queue:
/// it stores only one-shot consumption and resulting-commit outcomes.
/// </summary>
public sealed class JsonlCandidateIntroductionApprovalConsumptionStore
{
    private const int SchemaVersion = 1;
    private const int MaximumRecordCharacters = 4096;
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _lockPath;
    private readonly Dictionary<string, ConsumptionEntry> _byReceipt = new(StringComparer.Ordinal);
    private readonly HashSet<string> _candidateIds = new(StringComparer.Ordinal);
    private long _sequence;

    public JsonlCandidateIntroductionApprovalConsumptionStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A candidate-approval consumption journal path is required.", nameof(path));
        _path = Path.GetFullPath(path);
        _lockPath = _path + ".lock";
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
    }

    public void Consume(ConsumedCandidateIntroductionApproval consumption)
    {
        ArgumentNullException.ThrowIfNull(consumption);
        ValidateIdentity(consumption.ReceiptId, consumption.CandidateId, consumption.RequestDigest);
        if (consumption.ConsumedAt == default)
            throw new ArgumentException("A consumption timestamp is required.", nameof(consumption));

        lock (_gate)
        {
            using var fileLock = AcquireFileLock();
            Replay();
            if (_byReceipt.ContainsKey(consumption.ReceiptId) ||
                _candidateIds.Contains(consumption.CandidateId))
                throw new UnauthorizedAccessException("Candidate approval receipt or candidate identity has already been consumed.");

            Append(new JournalRecord(
                SchemaVersion, _sequence + 1, "consumed", consumption.ReceiptId,
                consumption.CandidateId, consumption.RequestDigest, consumption.ConsumedAt, null));
            _byReceipt.Add(consumption.ReceiptId,
                new ConsumptionEntry(consumption.CandidateId, consumption.RequestDigest, consumption.ConsumedAt, null));
            _candidateIds.Add(consumption.CandidateId);
            _sequence++;
        }
    }

    public void RecordOutcome(
        ConsumedCandidateIntroductionApproval consumption,
        string resultingCommitSha,
        DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(consumption);
        ValidateIdentity(consumption.ReceiptId, consumption.CandidateId, consumption.RequestDigest);
        RequireSha(resultingCommitSha, nameof(resultingCommitSha));
        if (recordedAt == default)
            throw new ArgumentException("An outcome timestamp is required.", nameof(recordedAt));

        lock (_gate)
        {
            using var fileLock = AcquireFileLock();
            Replay();
            if (!_byReceipt.TryGetValue(consumption.ReceiptId, out var entry) ||
                !string.Equals(entry.CandidateId, consumption.CandidateId, StringComparison.Ordinal) ||
                !string.Equals(entry.RequestDigest, consumption.RequestDigest, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Outcome does not match a durably consumed candidate approval.");

            if (recordedAt < entry.ConsumedAt)
                throw new ArgumentException("An outcome cannot be recorded before its approval was consumed.", nameof(recordedAt));
            if (entry.ResultingCommitSha is not null)
            {
                if (string.Equals(entry.ResultingCommitSha, resultingCommitSha, StringComparison.OrdinalIgnoreCase))
                    return;
                throw new InvalidOperationException("A consumed candidate approval already has a different resulting commit.");
            }

            Append(new JournalRecord(
                SchemaVersion, _sequence + 1, "outcome", consumption.ReceiptId,
                consumption.CandidateId, consumption.RequestDigest, recordedAt, resultingCommitSha.ToLowerInvariant()));
            _byReceipt[consumption.ReceiptId] = entry with { ResultingCommitSha = resultingCommitSha.ToLowerInvariant() };
            _sequence++;
        }
    }

    public IReadOnlyList<PendingCandidateIntroductionOutcome> GetUnresolvedOutcomes()
    {
        lock (_gate)
        {
            using var fileLock = AcquireFileLock();
            Replay();
            return Array.AsReadOnly(_byReceipt
                .Where(pair => pair.Value.ResultingCommitSha is null)
                .Select(pair => new PendingCandidateIntroductionOutcome(
                    pair.Key, pair.Value.CandidateId, pair.Value.RequestDigest, pair.Value.ConsumedAt))
                .OrderBy(entry => entry.ConsumedAt)
                .ThenBy(entry => entry.ReceiptId, StringComparer.Ordinal)
                .ToArray());
        }
    }

    public string? GetResultingCommitSha(string receiptId)
    {
        if (string.IsNullOrWhiteSpace(receiptId))
            throw new ArgumentException("A receipt identity is required.", nameof(receiptId));
        lock (_gate)
        {
            using var fileLock = AcquireFileLock();
            Replay();
            return _byReceipt.TryGetValue(receiptId, out var entry) ? entry.ResultingCommitSha : null;
        }
    }

    private FileStream AcquireFileLock()
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (timer.Elapsed < LockTimeout)
            {
                Thread.Sleep(25);
            }
            catch (IOException exception)
            {
                throw new TimeoutException("Timed out waiting for the candidate-approval consumption journal lock.", exception);
            }
        }
    }

    private void Replay()
    {
        _byReceipt.Clear();
        _candidateIds.Clear();
        _sequence = 0;
        if (!File.Exists(_path))
            return;

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 0)
        {
            stream.Position = stream.Length - 1;
            if (stream.ReadByte() != 10)
                throw new InvalidDataException("Candidate-approval consumption journal has an incomplete final record.");
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
        string? line;
        var lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line) || line.Length > MaximumRecordCharacters)
                throw new InvalidDataException($"Candidate-approval consumption record {lineNumber} is empty or oversized.");
            JournalRecord record;
            try
            {
                record = JsonSerializer.Deserialize<JournalRecord>(line, JsonOptions)
                    ?? throw new JsonException("Null consumption record.");
                Validate(record);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException)
            {
                throw new InvalidDataException($"Candidate-approval consumption record {lineNumber} is invalid.", exception);
            }

            if (record.Sequence != _sequence + 1)
                throw new InvalidDataException($"Candidate-approval consumption sequence is invalid at record {lineNumber}.");

            if (record.EventType == "consumed")
            {
                if (_byReceipt.ContainsKey(record.ReceiptId) || _candidateIds.Contains(record.CandidateId))
                    throw new InvalidDataException($"Candidate-approval receipt or candidate was consumed more than once at record {lineNumber}.");
                _byReceipt.Add(record.ReceiptId,
                    new ConsumptionEntry(record.CandidateId, record.RequestDigest, record.Timestamp, null));
                _candidateIds.Add(record.CandidateId);
            }
            else
            {
                if (!_byReceipt.TryGetValue(record.ReceiptId, out var entry) ||
                    !string.Equals(entry.CandidateId, record.CandidateId, StringComparison.Ordinal) ||
                    !string.Equals(entry.RequestDigest, record.RequestDigest, StringComparison.Ordinal) ||
                    record.Timestamp < entry.ConsumedAt || entry.ResultingCommitSha is not null)
                    throw new InvalidDataException($"Candidate-approval outcome has no unique matching consumption at record {lineNumber}.");
                _byReceipt[record.ReceiptId] = entry with { ResultingCommitSha = record.ResultingCommitSha };
            }
            _sequence = record.Sequence;
        }
    }

    private void Append(JournalRecord record)
    {
        var line = JsonSerializer.Serialize(record, JsonOptions);
        if (line.Length > MaximumRecordCharacters)
            throw new InvalidOperationException("Candidate-approval consumption record exceeds its size limit.");
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true))
        {
            writer.WriteLine(line);
            writer.Flush();
        }
        stream.Flush(flushToDisk: true);
    }

    private static void Validate(JournalRecord record)
    {
        if (record.SchemaVersion != SchemaVersion || record.Sequence <= 0 || record.Timestamp == default)
            throw new ArgumentException("Candidate-approval consumption metadata is invalid.");
        ValidateIdentity(record.ReceiptId, record.CandidateId, record.RequestDigest);
        if (record.EventType == "consumed")
        {
            if (record.ResultingCommitSha is not null)
                throw new ArgumentException("A consumed event cannot contain an outcome SHA.");
        }
        else if (record.EventType != "outcome" || record.ResultingCommitSha is null)
        {
            throw new ArgumentException("Candidate-approval consumption event type is invalid.");
        }
        else
        {
            RequireSha(record.ResultingCommitSha, nameof(record.ResultingCommitSha));
        }
    }

    private static void ValidateIdentity(string receiptId, string candidateId, string requestDigest)
    {
        if (string.IsNullOrWhiteSpace(receiptId) || receiptId.Length > 128 || receiptId.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(candidateId) || candidateId.Length > 128 || candidateId.Any(char.IsControl) ||
            requestDigest is not { Length: 64 } || !requestDigest.All(Uri.IsHexDigit))
            throw new ArgumentException("Candidate-approval consumption identity is invalid.");
    }

    private static void RequireSha(string value, string parameterName)
    {
        if (value is not { Length: 40 } || !value.All(Uri.IsHexDigit))
            throw new ArgumentException("A full 40-character hexadecimal commit SHA is required.", parameterName);
    }

    private sealed record ConsumptionEntry(
        string CandidateId, string RequestDigest, DateTimeOffset ConsumedAt, string? ResultingCommitSha);

    private sealed record JournalRecord(
        int SchemaVersion, long Sequence, string EventType, string ReceiptId,
        string CandidateId, string RequestDigest, DateTimeOffset Timestamp, string? ResultingCommitSha);
}

/// <summary>
/// Concrete one-shot consumer. Receipt authenticity and candidate binding remain the
/// authority's responsibility; this class supplies durable replay protection and outcome audit.
/// </summary>
public sealed class JsonlCandidateIntroductionApprovalConsumer : ICandidateIntroductionApprovalConsumer
{
    private readonly ICandidateIntroductionApprovalReceiptAuthority _authority;
    private readonly JsonlCandidateIntroductionApprovalConsumptionStore _store;
    private readonly Func<DateTimeOffset> _clock;

    public JsonlCandidateIntroductionApprovalConsumer(
        ICandidateIntroductionApprovalReceiptAuthority authority,
        JsonlCandidateIntroductionApprovalConsumptionStore store,
        Func<DateTimeOffset>? clock = null)
    {
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public async ValueTask<ConsumedCandidateIntroductionApproval> ConsumeAsync(
        CandidateIntroductionApprovalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestDigest = request.ComputeRequestDigest();
        var now = _clock();
        if (now == default)
            throw new InvalidOperationException("The host clock returned an invalid authorization time.");

        var grant = await _authority.ValidateAsync(request, now, cancellationToken).ConfigureAwait(false);
        if (grant is null ||
            string.IsNullOrWhiteSpace(grant.ReceiptId) ||
            string.IsNullOrWhiteSpace(grant.CandidateId) ||
            string.IsNullOrWhiteSpace(grant.Approver) ||
            !string.Equals(grant.RequestDigest, requestDigest, StringComparison.Ordinal) ||
            grant.IssuedAt == default || grant.ExpiresAt <= grant.IssuedAt ||
            grant.IssuedAt > now || grant.ExpiresAt <= now)
            throw new UnauthorizedAccessException("The human approval authority did not return a valid, current receipt for this exact candidate request.");

        var consumed = new ConsumedCandidateIntroductionApproval(
            grant.ReceiptId, grant.CandidateId, requestDigest, now);
        _store.Consume(consumed);
        return consumed;
    }

    public ValueTask RecordOutcomeAsync(
        ConsumedCandidateIntroductionApproval consumption,
        string resultingCommitSha,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _store.RecordOutcome(consumption, resultingCommitSha, _clock());
        return ValueTask.CompletedTask;
    }
}
