using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Immutable durable staging receipt for the exact producer-owned workflow-evidence packet bytes.
/// Staging is not acceptance: callers must reload through <see cref="LoadValidated"/> with a fresh
/// host workflow-trust decision and the current host-registered required-check bindings.
/// </summary>
public sealed record CiAiWorkflowEvidencePacketReceipt(
    int SchemaVersion,
    string RequestId,
    string OperationId,
    string IdempotencyKey,
    string TaskId,
    string CorrelationId,
    string Repository,
    string WorkflowPath,
    string WorkflowRef,
    string WorkflowSha,
    string CandidateRef,
    string CandidateSha,
    long RunId,
    int RunAttempt,
    int TaskAttemptNumber,
    string PacketSha256,
    string PacketBase64,
    DateTimeOffset StoredAt)
{
    public const int CurrentSchemaVersion = 1;
}

/// <summary>Append-only, single-process durable staging for exact CiAi V1 packet bytes.</summary>
public sealed class JsonlCiAiWorkflowEvidencePacketReceiptStore
{
    public const int MaximumPacketBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly HashSet<string> PropertyNames = new(StringComparer.Ordinal)
    {
        "schemaVersion", "requestId", "operationId", "idempotencyKey", "taskId", "correlationId",
        "repository", "workflowPath", "workflowRef", "workflowSha", "candidateRef", "candidateSha",
        "runId", "runAttempt", "taskAttemptNumber", "packetSha256", "packetBase64", "storedAt"
    };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<(string RequestId, int Attempt), CiAiWorkflowEvidencePacketReceipt> _receipts = new();

    public JsonlCiAiWorkflowEvidencePacketReceiptStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
            Replay();
    }

    /// <summary>
    /// Durably stages bytes only after the dispatch intent has been bound to an independently
    /// observed exact run and the repair attempt matches that same request/task/candidate/run.
    /// No workflow trust or required-check decision is persisted in this receipt.
    /// </summary>
    public CiAiWorkflowEvidencePacketReceiptAppendOutcome Stage(
        CiAiRequestTaskMappingSnapshot dispatch,
        WorkTaskRepairAttempt attempt,
        ReadOnlyMemory<byte> packetBytes,
        DateTimeOffset storedAt)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(attempt);
        var mapping = dispatch.Mapping.Validate();
        var binding = dispatch.RunBinding ?? throw new InvalidOperationException(
            "An evidence packet cannot be staged before the dispatch intent is bound to an exact provider run.");
        if (dispatch.Cancelled || storedAt == default)
            throw new InvalidOperationException("Cancelled dispatches and missing staging timestamps are not admissible.");
        binding.ValidateAgainst(mapping);
        attempt.Validate();
        ValidateAttemptBinding(mapping, binding, attempt, storedAt);
        ValidatePacketBytes(packetBytes);

        var digest = Convert.ToHexString(SHA256.HashData(packetBytes.Span)).ToLowerInvariant();
        var receipt = new CiAiWorkflowEvidencePacketReceipt(
            CiAiWorkflowEvidencePacketReceipt.CurrentSchemaVersion,
            mapping.RequestId, mapping.OperationId, mapping.IdempotencyKey,
            mapping.TaskId, mapping.CorrelationId, mapping.Repository, mapping.WorkflowPath,
            binding.WorkflowRef, binding.WorkflowSha, binding.CandidateRef, binding.CandidateSha,
            binding.RunId, binding.RunAttempt, attempt.AttemptNumber, digest,
            Convert.ToBase64String(packetBytes.Span), storedAt);

        lock (_gate)
        {
            var key = (receipt.RequestId, receipt.TaskAttemptNumber);
            if (_receipts.TryGetValue(key, out var existing))
                return existing with { StoredAt = receipt.StoredAt } == receipt
                    ? CiAiWorkflowEvidencePacketReceiptAppendOutcome.Duplicate
                    : CiAiWorkflowEvidencePacketReceiptAppendOutcome.Conflict;

            if (_receipts.Values.Any(item =>
                string.Equals(item.Repository, receipt.Repository, StringComparison.OrdinalIgnoreCase) &&
                item.RunId == receipt.RunId && item.RunAttempt == receipt.RunAttempt))
                return CiAiWorkflowEvidencePacketReceiptAppendOutcome.Conflict;

            WriteLine(receipt);
            _receipts.Add(key, receipt);
            return CiAiWorkflowEvidencePacketReceiptAppendOutcome.Appended;
        }
    }

    /// <summary>
    /// Reloads the exact staged bytes, rechecks every durable identity against the current
    /// dispatch and repair journals, then invokes the canonical CiAi V1 parser. Workflow trust
    /// and required-check bindings must be freshly supplied by the trusted host on every call.
    /// </summary>
    public CiWorkflowEvidencePacket LoadValidated(
        CiAiRequestTaskMappingSnapshot dispatch,
        WorkTaskRepairAttempt attempt,
        CiWorkflowDefinitionTrustDecision trustDecision,
        IEnumerable<CiWorkflowRequiredCheckBinding> expectedRequiredChecks)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(trustDecision);
        ArgumentNullException.ThrowIfNull(expectedRequiredChecks);
        var mapping = dispatch.Mapping.Validate();
        if (dispatch.Cancelled)
            throw new InvalidOperationException("Cancelled dispatches cannot reload workflow-evidence packets.");
        var binding = dispatch.RunBinding ?? throw new InvalidOperationException(
            "The dispatch intent is not bound to an exact provider run.");
        binding.ValidateAgainst(mapping);
        attempt.Validate();

        CiAiWorkflowEvidencePacketReceipt receipt;
        lock (_gate)
        {
            receipt = _receipts.TryGetValue((mapping.RequestId, attempt.AttemptNumber), out var found)
                ? found
                : throw new KeyNotFoundException("No staged workflow-evidence packet exists for this request and repair attempt.");
        }

        ValidateReceiptBinding(receipt, mapping, binding, attempt);
        var bytes = Convert.FromBase64String(receipt.PacketBase64);
        ValidatePacketBytes(bytes);
        var actualDigest = SHA256.HashData(bytes);
        if (!CryptographicOperations.FixedTimeEquals(actualDigest, Convert.FromHexString(receipt.PacketSha256)))
            throw new InvalidDataException("Staged workflow-evidence packet bytes do not match their durable SHA-256 digest.");

        var json = StrictUtf8.GetString(bytes);
        var packet = CiWorkflowEvidencePacket.FromJson(
            json, mapping.Repository, binding.RunId, binding.RunAttempt,
            receipt.PacketSha256, trustDecision, expectedRequiredChecks: expectedRequiredChecks);

        if (!string.Equals(packet.WorkflowPath, mapping.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(packet.Provenance.WorkflowSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.CandidateRef, mapping.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(packet.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            packet.RunId != binding.RunId || packet.RunAttempt != binding.RunAttempt)
            throw new InvalidDataException("Canonical CiAi packet provenance does not match the persisted dispatch and repair attempt.");

        return packet;
    }

    public IReadOnlyList<CiAiWorkflowEvidencePacketReceipt> GetAll()
    {
        lock (_gate)
            return Array.AsReadOnly(_receipts.Values
                .OrderBy(item => item.RequestId, StringComparer.Ordinal)
                .ThenBy(item => item.TaskAttemptNumber).ToArray());
    }

    private static void ValidateAttemptBinding(
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding,
        WorkTaskRepairAttempt attempt,
        DateTimeOffset storedAt)
    {
        var branch = mapping.CandidateRef["refs/heads/".Length..];
        if (mapping.TaskId != attempt.TaskId || mapping.CorrelationId != attempt.CorrelationId ||
            !string.Equals(mapping.Repository, attempt.Repository, StringComparison.OrdinalIgnoreCase) ||
            mapping.WorkflowPath != attempt.WorkflowPath || branch != attempt.Branch ||
            !string.Equals(mapping.CandidateSha, attempt.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            binding.RunId != attempt.CiRunId || binding.RunAttempt != attempt.CiRunAttempt ||
            attempt.ObservedAt < binding.BoundAt || storedAt < attempt.ObservedAt)
            throw new InvalidOperationException("Repair attempt does not match the persisted dispatch, exact run, candidate, or packet staging time.");
    }

    private static void ValidateReceiptBinding(
        CiAiWorkflowEvidencePacketReceipt receipt,
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding,
        WorkTaskRepairAttempt attempt)
    {
        var expected = new
        {
            RequestId = mapping.RequestId, OperationId = mapping.OperationId,
            IdempotencyKey = mapping.IdempotencyKey, TaskId = mapping.TaskId,
            CorrelationId = mapping.CorrelationId, Repository = mapping.Repository,
            WorkflowPath = mapping.WorkflowPath, WorkflowRef = binding.WorkflowRef,
            WorkflowSha = binding.WorkflowSha, CandidateRef = binding.CandidateRef,
            CandidateSha = binding.CandidateSha, RunId = binding.RunId,
            RunAttempt = binding.RunAttempt, TaskAttemptNumber = attempt.AttemptNumber
        };
        if (receipt.SchemaVersion != CiAiWorkflowEvidencePacketReceipt.CurrentSchemaVersion ||
            receipt.RequestId != expected.RequestId || receipt.OperationId != expected.OperationId ||
            receipt.IdempotencyKey != expected.IdempotencyKey || receipt.TaskId != expected.TaskId ||
            receipt.CorrelationId != expected.CorrelationId ||
            !string.Equals(receipt.Repository, expected.Repository, StringComparison.OrdinalIgnoreCase) ||
            receipt.WorkflowPath != expected.WorkflowPath || receipt.WorkflowRef != expected.WorkflowRef ||
            !string.Equals(receipt.WorkflowSha, expected.WorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            receipt.CandidateRef != expected.CandidateRef ||
            !string.Equals(receipt.CandidateSha, expected.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            receipt.RunId != expected.RunId || receipt.RunAttempt != expected.RunAttempt ||
            receipt.TaskAttemptNumber != expected.TaskAttemptNumber)
            throw new InvalidDataException("Staged packet receipt does not match the current persisted dispatch and repair attempt.");
        ValidateAttemptBinding(mapping, binding, attempt, receipt.StoredAt);
    }

    private static void ValidatePacketBytes(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is 0 or > MaximumPacketBytes ||
            (bytes.Length >= 3 && bytes.Span[0] == 0xEF && bytes.Span[1] == 0xBB && bytes.Span[2] == 0xBF))
            throw new InvalidDataException("Workflow-evidence packet is empty, oversized, or contains a UTF-8 BOM.");
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64
            });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Workflow-evidence packet must be a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Workflow-evidence packet is not valid bounded JSON.", exception);
        }
        _ = StrictUtf8.GetString(bytes.Span);
    }

    private void WriteLine(CiAiWorkflowEvidencePacketReceipt receipt)
    {
        var json = JsonSerializer.Serialize(receipt, JsonOptions);
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    private void Replay()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 0)
        {
            stream.Position = stream.Length - 1;
            if (stream.ReadByte() != 10)
                throw new InvalidDataException("Workflow-evidence receipt journal has an incomplete final record.");
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: false);
        string? line;
        var lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
                throw new InvalidDataException($"Workflow-evidence receipt journal contains an empty record at line {lineNumber}.");
            CiAiWorkflowEvidencePacketReceipt receipt;
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Workflow-evidence receipt must be a JSON object.");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in root.EnumerateObject())
                    if (!PropertyNames.Contains(property.Name) || !seen.Add(property.Name))
                        throw new InvalidDataException("Workflow-evidence receipt contains an unknown or duplicate property.");
                if (!seen.SetEquals(PropertyNames))
                    throw new InvalidDataException("Workflow-evidence receipt property set is incomplete.");
                receipt = JsonSerializer.Deserialize<CiAiWorkflowEvidencePacketReceipt>(line, JsonOptions)
                    ?? throw new InvalidDataException("Workflow-evidence receipt is null.");
                ValidateReceiptShape(receipt);
            }
            catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
            {
                throw new InvalidDataException($"Workflow-evidence receipt record {lineNumber} is invalid.", exception);
            }

            var key = (receipt.RequestId, receipt.TaskAttemptNumber);
            if (_receipts.ContainsKey(key) ||
                _receipts.Values.Any(item =>
                    item.OperationId == receipt.OperationId ||
                    item.IdempotencyKey == receipt.IdempotencyKey ||
                    (string.Equals(item.Repository, receipt.Repository, StringComparison.OrdinalIgnoreCase) &&
                     item.RunId == receipt.RunId && item.RunAttempt == receipt.RunAttempt)))
                throw new InvalidDataException("Workflow-evidence receipt journal contains duplicate request-attempt or provider-run identity.");
            _receipts.Add(key, receipt);
        }
    }

    private static void ValidateReceiptShape(CiAiWorkflowEvidencePacketReceipt receipt)
    {
        if (receipt.SchemaVersion != CiAiWorkflowEvidencePacketReceipt.CurrentSchemaVersion ||
            string.IsNullOrWhiteSpace(receipt.RequestId) || string.IsNullOrWhiteSpace(receipt.OperationId) ||
            string.IsNullOrWhiteSpace(receipt.IdempotencyKey) || string.IsNullOrWhiteSpace(receipt.TaskId) ||
            string.IsNullOrWhiteSpace(receipt.CorrelationId) ||
            receipt.Repository.Split('/').Length != 2 ||
            string.IsNullOrWhiteSpace(receipt.WorkflowPath) ||
            !receipt.WorkflowPath.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
            receipt.WorkflowSha is not { Length: 40 } || !receipt.WorkflowSha.All(Uri.IsHexDigit) ||
            receipt.CandidateSha is not { Length: 40 } || !receipt.CandidateSha.All(Uri.IsHexDigit) ||
            !receipt.CandidateRef.StartsWith("refs/heads/", StringComparison.Ordinal) ||
            receipt.RunId <= 0 || receipt.RunAttempt <= 0 || receipt.TaskAttemptNumber <= 0 ||
            receipt.StoredAt == default || receipt.PacketSha256 is not { Length: 64 } ||
            !receipt.PacketSha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Workflow-evidence receipt metadata is invalid.");

        var bytes = Convert.FromBase64String(receipt.PacketBase64);
        ValidatePacketBytes(bytes);
        if (!CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(bytes), Convert.FromHexString(receipt.PacketSha256)))
            throw new InvalidDataException("Workflow-evidence receipt packet digest does not match its exact bytes.");
    }
}

public enum CiAiWorkflowEvidencePacketReceiptAppendOutcome
{
    Appended,
    Duplicate,
    Conflict
}
