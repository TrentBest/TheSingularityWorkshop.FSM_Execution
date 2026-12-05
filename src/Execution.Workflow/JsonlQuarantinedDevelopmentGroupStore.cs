using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Append-only quarantine journal for opaque, serialized development-group revisions.
/// This store deliberately has no manifest or deserialization dependency.
/// </summary>
public sealed class JsonlQuarantinedDevelopmentGroupStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int MaximumSerializedPayloadBytes = 16 * 1024 * 1024;
    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<string, DevelopmentGroupSnapshot> _groups = new(StringComparer.Ordinal);

    public JsonlQuarantinedDevelopmentGroupStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A journal path is required.", nameof(path));
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
            Replay();
    }

    public DevelopmentGroupRevision Create(
        string groupId, string revisionId, ReadOnlySpan<byte> serializedBytes,
        string serializationFormat, string producer, string mandateId, string taskId,
        string turnId, IEnumerable<string>? supportingReferences, DateTimeOffset createdAt)
    {
        ValidateSerializedPayloadSize(serializedBytes.Length);
        var revision = DevelopmentGroupRevision.Create(groupId, revisionId, 1, null,
            serializedBytes.ToArray(), serializationFormat, producer, mandateId, taskId,
            turnId, supportingReferences, createdAt);
        ValidateRevision(revision);
        lock (_gate)
        {
            if (_groups.ContainsKey(groupId))
                throw new InvalidOperationException($"Development group '{groupId}' already exists.");
            Append(new DevelopmentGroupJournalEntry(1, DevelopmentGroupJournalEvent.RevisionCreated,
                revision, null, null));
            _groups.Add(groupId, new DevelopmentGroupSnapshot(revision,
                Array.Empty<DevelopmentGroupReviewDecision>(), Array.Empty<DevelopmentGroupMaterializationOutcome>()));
            return Clone(revision);
        }
    }

    /// <summary>
    /// Creates a revision whose supporting materials are first retained as immutable,
    /// content-addressed objects. Their digests become part of the revision review digest.
    /// </summary>
    public DevelopmentGroupRevision CreateWithSupportingArtifacts(
        string groupId, string revisionId, ReadOnlySpan<byte> serializedBytes,
        string serializationFormat, string producer, string mandateId, string taskId,
        string turnId, IEnumerable<ReadOnlyMemory<byte>> supportingArtifacts,
        DateTimeOffset createdAt, IQuarantinedSupportingArtifactStore artifactStore)
    {
        ValidateSerializedPayloadSize(serializedBytes.Length);
        var references = StoreSupportingArtifacts(supportingArtifacts, artifactStore);
        return Create(groupId, revisionId, serializedBytes, serializationFormat, producer,
            mandateId, taskId, turnId, references, createdAt);
    }

    /// <summary>
    /// Adds a new immutable revision with retained, content-addressed supporting materials.
    /// </summary>
    public DevelopmentGroupRevision AddRevisionWithSupportingArtifacts(
        string groupId, string revisionId, ReadOnlySpan<byte> serializedBytes,
        string serializationFormat, string producer, string mandateId, string taskId,
        string turnId, IEnumerable<ReadOnlyMemory<byte>> supportingArtifacts,
        DateTimeOffset createdAt, IQuarantinedSupportingArtifactStore artifactStore)
    {
        ValidateSerializedPayloadSize(serializedBytes.Length);
        var references = StoreSupportingArtifacts(supportingArtifacts, artifactStore);
        return AddRevision(groupId, revisionId, serializedBytes, serializationFormat, producer,
            mandateId, taskId, turnId, references, createdAt);
    }

    public DevelopmentGroupRevision AddRevision(
        string groupId, string revisionId, ReadOnlySpan<byte> serializedBytes,
        string serializationFormat, string producer, string mandateId, string taskId,
        string turnId, IEnumerable<string>? supportingReferences, DateTimeOffset createdAt)
    {
        ValidateSerializedPayloadSize(serializedBytes.Length);
        lock (_gate)
        {
            var current = GetSnapshot(groupId);
            var revision = DevelopmentGroupRevision.Create(groupId, revisionId,
                current.Latest.Sequence + 1, current.Latest.RevisionId, serializedBytes.ToArray(),
                serializationFormat, producer, mandateId, taskId, turnId, supportingReferences, createdAt);
            ValidateRevision(revision);
            if (current.Revisions.Any(x => x.RevisionId == revisionId))
                throw new InvalidOperationException($"Revision '{revisionId}' already exists.");
            var journalSequence = NextSequence(groupId);
            Append(new DevelopmentGroupJournalEntry(journalSequence, DevelopmentGroupJournalEvent.RevisionCreated,
                revision, null, null));
            _groups[groupId] = current with { Latest = Clone(revision),
                Revisions = current.Revisions.Append(Clone(revision)).ToArray(), JournalSequence = journalSequence };
            return Clone(revision);
        }
    }

    public DevelopmentGroupReviewDecision Decide(
        string groupId, string revisionId, string revisionSha256, string supportingMaterialSha256,
        DevelopmentGroupReviewStatus status, string authenticatedApprover, string reason, DateTimeOffset decidedAt)
    {
        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status));
        if (decidedAt == default)
            throw new ArgumentException("A review decision timestamp is required.", nameof(decidedAt));
        ValidateText(authenticatedApprover, nameof(authenticatedApprover), 256);
        ValidateText(reason, nameof(reason), 2048);
        lock (_gate)
        {
            var snapshot = GetSnapshot(groupId);
            var revision = snapshot.Revisions.SingleOrDefault(x => x.RevisionId == revisionId)
                ?? throw new KeyNotFoundException($"Unknown revision '{revisionId}'.");
            if (revision.RevisionId != snapshot.Latest.RevisionId)
                throw new InvalidOperationException("Only the latest group revision can be reviewed.");
            if (snapshot.Decisions.Any(x => x.RevisionId == revisionId))
                throw new InvalidOperationException("This exact revision already has a terminal review decision.");
            VerifyRevision(revision);
            if (!FixedEquals(revision.Sha256, revisionSha256) ||
                !FixedEquals(revision.SupportingMaterialSha256, supportingMaterialSha256))
                throw new InvalidOperationException("The review decision does not bind to the exact revision and supporting material.");
            var decision = new DevelopmentGroupReviewDecision(groupId, revisionId, revision.Sha256,
                revision.SupportingMaterialSha256, status, authenticatedApprover, reason, decidedAt);
            var journalSequence = NextSequence(groupId);
            Append(new DevelopmentGroupJournalEntry(journalSequence, DevelopmentGroupJournalEvent.ReviewDecided,
                null, decision, null));
            _groups[groupId] = snapshot with { Decisions = snapshot.Decisions.Append(decision).ToArray(),
                JournalSequence = journalSequence };
            return decision;
        }
    }

    /// <summary>Returns exact bytes only when an authenticated approval matches the current revision and its support digest.</summary>
    public ApprovedDevelopmentGroupPayload GetApprovedPayload(string groupId, string revisionId)
    {
        lock (_gate)
        {
            var snapshot = GetSnapshot(groupId);
            var revision = snapshot.Revisions.SingleOrDefault(x => x.RevisionId == revisionId)
                ?? throw new KeyNotFoundException($"Unknown revision '{revisionId}'.");
            var decision = snapshot.Decisions.SingleOrDefault(x => x.RevisionId == revisionId);
            if (decision is null || decision.Status != DevelopmentGroupReviewStatus.Approved ||
                revisionId != snapshot.Latest.RevisionId ||
                !FixedEquals(decision.RevisionSha256, revision.Sha256) ||
                !FixedEquals(decision.SupportingMaterialSha256, revision.SupportingMaterialSha256))
                throw new InvalidOperationException("No current approval exists for this exact development-group revision.");
            VerifyRevision(revision);
            return new ApprovedDevelopmentGroupPayload(Clone(revision), decision, revision.SerializedBytes.ToArray());
        }
    }

    /// <summary>
    /// Loads the exact approved candidate and every supporting artifact covered by
    /// its review digest. Missing or corrupt artifacts fail closed.
    /// </summary>
    public ApprovedDevelopmentGroupReviewBundle GetApprovedReviewBundle(
        string groupId, string revisionId, IQuarantinedSupportingArtifactStore artifactStore)
    {
        ArgumentNullException.ThrowIfNull(artifactStore);
        var candidate = GetApprovedPayload(groupId, revisionId);
        var artifacts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var reference in candidate.Revision.SupportingReferences)
        {
            const string prefix = "artifact:sha256:";
            if (!reference.StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidDataException("The approved review revision contains a non-content-addressed supporting reference.");
            var digest = reference[prefix.Length..];
            if (digest.Length != 64 || digest.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("The approved review revision contains an invalid supporting artifact digest.");
            var bytes = artifactStore.Get(digest);
            if (!FixedEquals(Hash(bytes), digest))
                throw new InvalidDataException("A supporting artifact store returned bytes that do not match the approved digest.");
            artifacts.Add(digest, bytes);
        }

        // Re-read the journal snapshot after artifact retrieval so a concurrent
        // revision cannot cause a stale bundle to be returned as current.
        lock (_gate)
        {
            var current = GetSnapshot(groupId);
            if (current.Latest.RevisionId != revisionId ||
                !current.Decisions.Any(x => x.RevisionId == revisionId &&
                    x.Status == DevelopmentGroupReviewStatus.Approved &&
                    FixedEquals(x.RevisionSha256, candidate.Revision.Sha256) &&
                    FixedEquals(x.SupportingMaterialSha256, candidate.Revision.SupportingMaterialSha256)))
                throw new InvalidOperationException("The approved review revision changed while its bundle was being loaded.");
        }

        return new ApprovedDevelopmentGroupReviewBundle(candidate,
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, byte[]>(artifacts));
    }

    public DevelopmentGroupMaterializationOutcome RecordMaterializationOutcome(
        string groupId, string revisionId, string revisionSha256, bool succeeded,
        string outcomeCode, string detail, DateTimeOffset occurredAt)
    {
        ValidateText(outcomeCode, nameof(outcomeCode), 128);
        ValidateText(detail, nameof(detail), 2048);
        if (occurredAt == default)
            throw new ArgumentException("A materialization outcome timestamp is required.", nameof(occurredAt));
        lock (_gate)
        {
            var payload = GetApprovedPayload(groupId, revisionId);
            if (!FixedEquals(payload.Revision.Sha256, revisionSha256))
                throw new InvalidOperationException("Materialization outcome is not bound to the approved digest.");
            var snapshot = GetSnapshot(groupId);
            if (snapshot.MaterializationOutcomes.Any(x => x.RevisionId == revisionId))
                throw new InvalidOperationException("A materialization outcome is already recorded for this revision.");
            var outcome = new DevelopmentGroupMaterializationOutcome(groupId, revisionId,
                revisionSha256, succeeded, outcomeCode, detail, occurredAt);
            var journalSequence = NextSequence(groupId);
            Append(new DevelopmentGroupJournalEntry(journalSequence, DevelopmentGroupJournalEvent.MaterializationRecorded,
                null, null, outcome));
            _groups[groupId] = snapshot with {
                MaterializationOutcomes = snapshot.MaterializationOutcomes.Append(outcome).ToArray(),
                JournalSequence = journalSequence
            };
            return outcome;
        }
    }

    public DevelopmentGroupSnapshot Get(string groupId)
    {
        lock (_gate)
            return Clone(GetSnapshot(groupId));
    }

    private DevelopmentGroupSnapshot GetSnapshot(string groupId) =>
        _groups.TryGetValue(groupId, out var snapshot)
            ? snapshot
            : throw new KeyNotFoundException($"Unknown development group '{groupId}'.");

    private long NextSequence(string groupId) =>
        _groups.TryGetValue(groupId, out var snapshot)
            ? snapshot.JournalSequence + 1
            : 1;

    private void Replay()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        string? line;
        var lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            DevelopmentGroupJournalEntry entry;
            try
            {
                entry = JsonSerializer.Deserialize<DevelopmentGroupJournalEntry>(line, JsonOptions)
                    ?? throw new InvalidDataException("Null journal entry.");
                ApplyReplay(entry);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                throw new InvalidDataException($"Quarantine journal record {lineNumber} is invalid.", exception);
            }
        }
    }

    private void ApplyReplay(DevelopmentGroupJournalEntry entry)
    {
        if (entry.Sequence <= 0 || !Enum.IsDefined(entry.Event))
            throw new InvalidDataException("Journal sequence or event is invalid.");
        switch (entry.Event)
        {
            case DevelopmentGroupJournalEvent.RevisionCreated:
            {
                if (entry.Revision is null || entry.Decision is not null || entry.Outcome is not null)
                    throw new InvalidDataException("Revision journal record has an invalid shape.");
                var revision = entry.Revision;
                ValidateRevision(revision);
                if (!_groups.TryGetValue(revision.GroupId, out var existing))
                {
                    if (entry.Sequence != 1 || revision.Sequence != 1 || revision.PreviousRevisionId is not null)
                        throw new InvalidDataException("A development group must begin with revision one.");
                    _groups.Add(revision.GroupId, new DevelopmentGroupSnapshot(revision,
                        new[] { revision }, Array.Empty<DevelopmentGroupReviewDecision>(),
                        Array.Empty<DevelopmentGroupMaterializationOutcome>(), entry.Sequence));
                }
                else
                {
                    if (entry.Sequence != existing.JournalSequence + 1 ||
                        revision.Sequence != existing.Latest.Sequence + 1 ||
                        revision.PreviousRevisionId != existing.Latest.RevisionId ||
                        existing.Revisions.Any(x => x.RevisionId == revision.RevisionId))
                        throw new InvalidDataException("Development-group revision history is discontinuous or mutable.");
                    _groups[revision.GroupId] = existing with {
                        Latest = revision, Revisions = existing.Revisions.Append(revision).ToArray(),
                        JournalSequence = entry.Sequence
                    };
                }
                break;
            }
            case DevelopmentGroupJournalEvent.ReviewDecided:
            {
                if (entry.Decision is null || entry.Revision is not null || entry.Outcome is not null)
                    throw new InvalidDataException("Review journal record has an invalid shape.");
                var decision = entry.Decision;
                ValidateDecision(decision);
                var snapshot = GetSnapshot(decision.GroupId);
                var revision = snapshot.Revisions.SingleOrDefault(x => x.RevisionId == decision.RevisionId)
                    ?? throw new InvalidDataException("Review references an unknown revision.");
                if (entry.Sequence != snapshot.JournalSequence + 1 ||
                    revision.RevisionId != snapshot.Latest.RevisionId ||
                    snapshot.Decisions.Any(x => x.RevisionId == decision.RevisionId) ||
                    !FixedEquals(revision.Sha256, decision.RevisionSha256) ||
                    !FixedEquals(revision.SupportingMaterialSha256, decision.SupportingMaterialSha256))
                    throw new InvalidDataException("Review decision is not bound to the latest immutable revision.");
                _groups[decision.GroupId] = snapshot with {
                    Decisions = snapshot.Decisions.Append(decision).ToArray(), JournalSequence = entry.Sequence
                };
                break;
            }
            case DevelopmentGroupJournalEvent.MaterializationRecorded:
            {
                if (entry.Outcome is null || entry.Revision is not null || entry.Decision is not null)
                    throw new InvalidDataException("Materialization journal record has an invalid shape.");
                var outcome = entry.Outcome;
                ValidateOutcome(outcome);
                var snapshot = GetSnapshot(outcome.GroupId);
                var decision = snapshot.Decisions.SingleOrDefault(x => x.RevisionId == outcome.RevisionId);
                var revision = snapshot.Revisions.SingleOrDefault(x => x.RevisionId == outcome.RevisionId);
                if (entry.Sequence != snapshot.JournalSequence + 1 || decision?.Status != DevelopmentGroupReviewStatus.Approved ||
                    revision is null || revision.RevisionId != snapshot.Latest.RevisionId ||
                    !FixedEquals(revision.Sha256, outcome.RevisionSha256) ||
                    !FixedEquals(decision.RevisionSha256, outcome.RevisionSha256) ||
                    snapshot.MaterializationOutcomes.Any(x => x.RevisionId == outcome.RevisionId))
                    throw new InvalidDataException("Materialization outcome is not bound to one approved revision.");
                _groups[outcome.GroupId] = snapshot with {
                    MaterializationOutcomes = snapshot.MaterializationOutcomes.Append(outcome).ToArray(),
                    JournalSequence = entry.Sequence
                };
                break;
            }
            default:
                throw new InvalidDataException("Unknown journal event.");
        }
    }

    private void Append(DevelopmentGroupJournalEntry entry)
    {
        var json = JsonSerializer.Serialize(entry, JsonOptions);
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    private static string[] StoreSupportingArtifacts(
        IEnumerable<ReadOnlyMemory<byte>> supportingArtifacts,
        IQuarantinedSupportingArtifactStore artifactStore)
    {
        ArgumentNullException.ThrowIfNull(supportingArtifacts);
        ArgumentNullException.ThrowIfNull(artifactStore);
        const int maximumArtifacts = 256;
        const long maximumTotalBytes = 64L * 1024 * 1024;
        var references = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        long totalBytes = 0;
        foreach (var artifact in supportingArtifacts)
        {
            if (++count > maximumArtifacts)
                throw new ArgumentOutOfRangeException(nameof(supportingArtifacts), "A development group may reference at most 256 supporting artifacts.");
            totalBytes = checked(totalBytes + artifact.Length);
            if (totalBytes > maximumTotalBytes)
                throw new ArgumentOutOfRangeException(nameof(supportingArtifacts), "Supporting artifacts exceed the 64 MiB aggregate limit.");
            var digest = artifactStore.Put(artifact.Span);
            ValidateHash(digest, nameof(artifactStore));
            references.Add("artifact:sha256:" + digest.ToLowerInvariant());
        }
        return references.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    private static void ValidateRevision(DevelopmentGroupRevision revision)
    {
        ValidateSerializedPayloadSizeForStoredRecord(revision.SerializedBytes?.Length ?? -1);
        ValidateText(revision.GroupId, nameof(revision.GroupId), 128);
        ValidateText(revision.RevisionId, nameof(revision.RevisionId), 128);
        ValidateText(revision.SerializationFormat, nameof(revision.SerializationFormat), 128);
        ValidateText(revision.Producer, nameof(revision.Producer), 256);
        ValidateText(revision.MandateId, nameof(revision.MandateId), 128);
        ValidateText(revision.TaskId, nameof(revision.TaskId), 128);
        ValidateText(revision.TurnId, nameof(revision.TurnId), 128);
        if (revision.Sequence <= 0 || revision.CreatedAt == default || revision.SerializedBytes is null ||
            revision.ByteLength != revision.SerializedBytes.Length || revision.SupportingReferences is null ||
            revision.SupportingReferences.Count > 256 ||
            revision.SupportingReferences.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 2048 || x.Any(char.IsControl)) ||
            !FixedEquals(revision.Sha256, Hash(revision.SerializedBytes)) ||
            !FixedEquals(revision.SupportingMaterialSha256, HashSupport(revision.SupportingReferences)))
            throw new ArgumentException("Development-group revision integrity validation failed.");
        if (revision.Sequence == 1 && revision.PreviousRevisionId is not null ||
            revision.Sequence > 1 && string.IsNullOrWhiteSpace(revision.PreviousRevisionId))
            throw new ArgumentException("Revision ancestry is invalid.");
        if (revision.PreviousRevisionId is not null)
            ValidateText(revision.PreviousRevisionId, nameof(revision.PreviousRevisionId), 128);
    }

    private static void ValidateDecision(DevelopmentGroupReviewDecision decision)
    {
        ValidateText(decision.GroupId, nameof(decision.GroupId), 128);
        ValidateText(decision.RevisionId, nameof(decision.RevisionId), 128);
        ValidateHash(decision.RevisionSha256, nameof(decision.RevisionSha256));
        ValidateHash(decision.SupportingMaterialSha256, nameof(decision.SupportingMaterialSha256));
        ValidateText(decision.AuthenticatedApprover, nameof(decision.AuthenticatedApprover), 256);
        ValidateText(decision.Reason, nameof(decision.Reason), 2048);
        if (!Enum.IsDefined(decision.Status) || decision.DecidedAt == default)
            throw new ArgumentException("Review decision status or timestamp is invalid.");
    }

    private static void ValidateOutcome(DevelopmentGroupMaterializationOutcome outcome)
    {
        ValidateText(outcome.GroupId, nameof(outcome.GroupId), 128);
        ValidateText(outcome.RevisionId, nameof(outcome.RevisionId), 128);
        ValidateHash(outcome.RevisionSha256, nameof(outcome.RevisionSha256));
        ValidateText(outcome.OutcomeCode, nameof(outcome.OutcomeCode), 128);
        ValidateText(outcome.Detail, nameof(outcome.Detail), 2048);
        if (outcome.OccurredAt == default)
            throw new ArgumentException("Materialization outcome timestamp is invalid.");
    }

    private static void ValidateSerializedPayloadSize(int byteLength)
    {
        if (byteLength < 0 || byteLength > MaximumSerializedPayloadBytes)
            throw new ArgumentOutOfRangeException(nameof(byteLength),
                $"A serialized development-group candidate may not exceed {MaximumSerializedPayloadBytes} bytes.");
    }

    private static void ValidateSerializedPayloadSizeForStoredRecord(int byteLength)
    {
        if (byteLength < 0 || byteLength > MaximumSerializedPayloadBytes)
            throw new ArgumentException(
                $"A serialized development-group candidate may not exceed {MaximumSerializedPayloadBytes} bytes.");
    }

    private static void ValidateHash(string value, string name)
    {
        if (value is null || value.Length != 64 || value.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException($"'{name}' must be a SHA-256 hexadecimal digest.", name);
    }

    private static void VerifyRevision(DevelopmentGroupRevision revision) => ValidateRevision(revision);
    private static DevelopmentGroupRevision Clone(DevelopmentGroupRevision revision) =>
        revision with { SerializedBytes = revision.SerializedBytes.ToArray(),
            SupportingReferences = Array.AsReadOnly(revision.SupportingReferences.ToArray()) };

    private static DevelopmentGroupSnapshot Clone(DevelopmentGroupSnapshot snapshot) =>
        snapshot with { Latest = Clone(snapshot.Latest), Revisions = snapshot.Revisions.Select(Clone).ToArray(),
            Decisions = snapshot.Decisions.ToArray(), MaterializationOutcomes = snapshot.MaterializationOutcomes.ToArray() };

    private static string Hash(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string HashSupport(IReadOnlyList<string> references) =>
        Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(references.OrderBy(x => x, StringComparer.Ordinal), JsonOptions)));

    private static bool FixedEquals(string? left, string? right) =>
        left is not null && right is not null && left.Length == right.Length &&
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(left.ToLowerInvariant()), Encoding.ASCII.GetBytes(right.ToLowerInvariant()));

    private static void ValidateText(string value, string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Any(char.IsControl))
            throw new ArgumentException($"'{name}' is required and must be bounded printable text.", name);
    }
}

public enum DevelopmentGroupReviewStatus { Approved, Rejected }
public enum DevelopmentGroupJournalEvent { RevisionCreated, ReviewDecided, MaterializationRecorded }

public sealed record DevelopmentGroupRevision(
    string GroupId, string RevisionId, long Sequence, string? PreviousRevisionId,
    byte[] SerializedBytes, string Sha256, long ByteLength, string SerializationFormat,
    string Producer, string MandateId, string TaskId, string TurnId,
    IReadOnlyList<string> SupportingReferences, string SupportingMaterialSha256, DateTimeOffset CreatedAt)
{
    internal static DevelopmentGroupRevision Create(string groupId, string revisionId, long sequence,
        string? previousRevisionId, byte[] bytes, string serializationFormat, string producer,
        string mandateId, string taskId, string turnId, IEnumerable<string>? references, DateTimeOffset createdAt)
    {
        var support = (references ?? Array.Empty<string>()).ToArray();
        var revision = new DevelopmentGroupRevision(groupId, revisionId, sequence, previousRevisionId,
            bytes.ToArray(), Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.LongLength,
            serializationFormat, producer, mandateId, taskId, turnId, Array.AsReadOnly(support),
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                support.OrderBy(x => x, StringComparer.Ordinal), new JsonSerializerOptions(JsonSerializerDefaults.Web)))))
                .ToLowerInvariant(), createdAt);
        ValidateCreation(revision);
        return revision;
    }

    private static void ValidateCreation(DevelopmentGroupRevision revision)
    {
        if (revision.Sequence <= 0 || revision.CreatedAt == default || revision.SerializedBytes.Length != revision.ByteLength ||
            string.IsNullOrWhiteSpace(revision.GroupId) || string.IsNullOrWhiteSpace(revision.RevisionId) ||
            string.IsNullOrWhiteSpace(revision.SerializationFormat) || string.IsNullOrWhiteSpace(revision.Producer) ||
            string.IsNullOrWhiteSpace(revision.MandateId) || string.IsNullOrWhiteSpace(revision.TaskId) ||
            string.IsNullOrWhiteSpace(revision.TurnId) || revision.SupportingReferences.Any(string.IsNullOrWhiteSpace) ||
            (revision.Sequence == 1 && revision.PreviousRevisionId is not null) ||
            (revision.Sequence > 1 && string.IsNullOrWhiteSpace(revision.PreviousRevisionId)))
            throw new ArgumentException("Development-group revision metadata is invalid.");
    }
}

public sealed record DevelopmentGroupReviewDecision(
    string GroupId, string RevisionId, string RevisionSha256, string SupportingMaterialSha256,
    DevelopmentGroupReviewStatus Status, string AuthenticatedApprover, string Reason, DateTimeOffset DecidedAt);

public sealed record DevelopmentGroupMaterializationOutcome(
    string GroupId, string RevisionId, string RevisionSha256, bool Succeeded,
    string OutcomeCode, string Detail, DateTimeOffset OccurredAt);

public sealed record ApprovedDevelopmentGroupPayload(
    DevelopmentGroupRevision Revision, DevelopmentGroupReviewDecision Decision, byte[] Bytes);

public sealed record DevelopmentGroupSnapshot(
    DevelopmentGroupRevision Latest,
    IReadOnlyList<DevelopmentGroupRevision> Revisions,
    IReadOnlyList<DevelopmentGroupReviewDecision> Decisions,
    IReadOnlyList<DevelopmentGroupMaterializationOutcome> MaterializationOutcomes,
    long JournalSequence)
{
    internal DevelopmentGroupSnapshot(DevelopmentGroupRevision latest,
        IReadOnlyList<DevelopmentGroupReviewDecision> decisions,
        IReadOnlyList<DevelopmentGroupMaterializationOutcome> outcomes)
        : this(latest, new[] { latest }, decisions, outcomes, 1) { }
}

public sealed record DevelopmentGroupJournalEntry(
    long Sequence, DevelopmentGroupJournalEvent Event, DevelopmentGroupRevision? Revision,
    DevelopmentGroupReviewDecision? Decision, DevelopmentGroupMaterializationOutcome? Outcome);
