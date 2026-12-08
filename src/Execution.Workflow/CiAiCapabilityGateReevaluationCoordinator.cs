using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TheSingularityWorkshop.Execution;

public enum CiAiCapabilityGateState
{
    Waiting,
    Satisfied,
    Blocked
}

/// <summary>
/// A provider capability result correlated to a distinct consumer candidate and target CI run.
/// Provider and consumer repository/SHA/run identities are intentionally never conflated.
/// </summary>
public sealed record CiAiCapabilityGateObservation(
    int SchemaVersion,
    string RequestId,
    string OperationId,
    string ConsumerRepository,
    string GateId,
    long ConsumerRunId,
    int ConsumerRunAttempt,
    string CandidateSha,
    string ProviderRepository,
    string ProviderSourceSha,
    long ProviderRunId,
    int ProviderRunAttempt,
    string CapabilityVersion,
    bool IsProtectedPushEvidence,
    CiAiCapabilityGateState State,
    string EvidenceSha256,
    string? ReasonCode,
    DateTimeOffset ObservedAt)
{
    public const int CurrentSchemaVersion = 1;

    internal CiAiCapabilityGateObservation ValidateStructure()
    {
        static bool Clean(string? value, int maximum = 256) =>
            !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && !value.Any(char.IsControl);
        static bool Repository(string? value)
        {
            var parts = value?.Split('/') ?? Array.Empty<string>();
            return parts.Length == 2 && parts.All(part => Clean(part, 100));
        }
        static bool Sha(string? value, int length) =>
            value is { Length: var actual } && actual == length && value.All(Uri.IsHexDigit);

        if (SchemaVersion != CurrentSchemaVersion ||
            !Clean(RequestId) || !Clean(OperationId) || !Repository(ConsumerRepository) ||
            !Clean(GateId) || ConsumerRunId <= 0 || ConsumerRunAttempt <= 0 ||
            !Sha(CandidateSha, 40) || !Repository(ProviderRepository) ||
            !Sha(ProviderSourceSha, 40) || ProviderRunId <= 0 || ProviderRunAttempt <= 0 ||
            !Clean(CapabilityVersion, 128) || !Enum.IsDefined(State) ||
            !Sha(EvidenceSha256, 64) ||
            (ReasonCode is not null && !Clean(ReasonCode, 128)) ||
            ObservedAt == default)
            throw new ArgumentException("CiAi capability observation fields are malformed.");
        return this;
    }

    public CiAiCapabilityGateObservation ValidateAgainst(
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding,
        string expectedGateId,
        string expectedProviderRepository,
        string expectedCapabilityVersion,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedGateId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedProviderRepository);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedCapabilityVersion);
        ValidateStructure();

        if (now == default ||
            RequestId != mapping.RequestId || OperationId != mapping.OperationId ||
            !string.Equals(ConsumerRepository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            GateId != expectedGateId || ConsumerRunId != binding.RunId ||
            ConsumerRunAttempt != binding.RunAttempt ||
            !string.Equals(CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(ProviderRepository, expectedProviderRepository, StringComparison.OrdinalIgnoreCase) ||
            CapabilityVersion != expectedCapabilityVersion ||
            ObservedAt < binding.BoundAt || ObservedAt > now)
            throw new InvalidOperationException("CiAi capability observation does not match the persisted consumer request, provider policy, or exact target run binding.");
        return this;
    }
}

/// <summary>Host-owned provider/capability policy for one dependency gate.</summary>
public sealed record CiAiCapabilityGatePolicy(
    string GateId,
    string ProviderRepository,
    string CapabilityVersion,
    bool RequireProtectedPush)
{
    public CiAiCapabilityGatePolicy Validate()
    {
        static bool Clean(string? value, int maximum) =>
            !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && !value.Any(char.IsControl);
        var parts = ProviderRepository?.Split('/') ?? Array.Empty<string>();
        if (!Clean(GateId, 256) || parts.Length != 2 ||
            parts.Any(part => !Clean(part, 100)) || !Clean(CapabilityVersion, 128))
            throw new ArgumentException("CiAi capability gate policy is malformed.");
        return this;
    }
}

/// <summary>
/// Immutable host-owned policy registry. Workflow/model/callback data cannot select a provider
/// repository, capability version, or protected-push requirement.
/// </summary>
public sealed class CiAiCapabilityGatePolicyRegistry
{
    private readonly IReadOnlyDictionary<string, CiAiCapabilityGatePolicy> _policies;

    public CiAiCapabilityGatePolicyRegistry(IEnumerable<CiAiCapabilityGatePolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(policies);
        var registered = new Dictionary<string, CiAiCapabilityGatePolicy>(StringComparer.Ordinal);
        foreach (var policy in policies)
        {
            ArgumentNullException.ThrowIfNull(policy);
            policy.Validate();
            if (!registered.TryAdd(policy.GateId, policy))
                throw new ArgumentException("CiAi capability gate policy IDs must be unique.", nameof(policies));
        }
        if (registered.Count == 0)
            throw new ArgumentException("At least one CiAi capability gate policy is required.", nameof(policies));
        _policies = new System.Collections.ObjectModel.ReadOnlyDictionary<string, CiAiCapabilityGatePolicy>(registered);
    }

    public CiAiCapabilityGatePolicy Resolve(string gateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gateId);
        return _policies.TryGetValue(gateId, out var policy)
            ? policy
            : throw new KeyNotFoundException($"No host-owned CiAi capability gate policy is registered for '{gateId}'.");
    }
}

/// <summary>
/// Trusted host adapter seam. Implementations must invoke CiAi's complete exact-SHA observer,
/// including envelope, TRX/provenance, provider ZIP bytes, FSMB identity, and exact-source blobs.
/// Provider-authored booleans or callback metadata are never verification inputs.
/// </summary>
public interface ICiAiCapabilityGateObserver
{
    Task<CiAiCapabilityGateObservation> ObserveAsync(
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding consumerRunBinding,
        string gateId,
        string providerRepository,
        string capabilityVersion,
        CancellationToken cancellationToken);
}

/// <summary>
/// Idempotent sink for deterministic composite-gate reevaluation only. It must not allocate
/// an LLM turn, dispatch a workflow, or grant repository authority. TransitionId is its key.
/// </summary>
public interface ICiAiGateReevaluationSink
{
    Task ReevaluateAsync(CiAiGateReevaluationEvent reevaluation, CancellationToken cancellationToken);
}

public sealed record CiAiGateReevaluationEvent(
    string TransitionId,
    string RequestId,
    string OperationId,
    string TaskId,
    string CorrelationId,
    string ConsumerRepository,
    string CandidateSha,
    long ConsumerRunId,
    int ConsumerRunAttempt,
    string GateId,
    string ProviderRepository,
    string ProviderSourceSha,
    long ProviderRunId,
    int ProviderRunAttempt,
    string CapabilityVersion,
    bool IsProtectedPushEvidence,
    CiAiCapabilityGateState State,
    string EvidenceSha256,
    string? ReasonCode,
    DateTimeOffset ObservedAt);

public enum CiAiCapabilityGateJournalOutcome
{
    Appended,
    Duplicate,
    Conflict
}

/// <summary>
/// Append-only single-process journal. Waiting may be refreshed; Satisfied and Blocked are
/// terminal for one immutable consumer/provider run pair. Replay rejects discontinuous history.
/// </summary>
public sealed class JsonlCiAiCapabilityGateObservationJournal
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<string, CiAiCapabilityGateObservation> _latest = new(StringComparer.Ordinal);

    public JsonlCiAiCapabilityGateObservationJournal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
            Replay();
    }

    public CiAiCapabilityGateJournalOutcome Record(CiAiCapabilityGateObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        observation.ValidateStructure();
        var key = Scope(observation.RequestId, observation.GateId);
        lock (_gate)
        {
            if (_latest.TryGetValue(key, out var previous))
            {
                if (previous == observation)
                    return CiAiCapabilityGateJournalOutcome.Duplicate;
                if (previous.State != CiAiCapabilityGateState.Waiting ||
                    observation.ObservedAt < previous.ObservedAt ||
                    !SameRun(previous, observation))
                    return CiAiCapabilityGateJournalOutcome.Conflict;
            }

            Append(observation);
            _latest[key] = observation;
            return CiAiCapabilityGateJournalOutcome.Appended;
        }
    }

    public CiAiCapabilityGateObservation? Get(string requestId, string gateId)
    {
        lock (_gate)
            return _latest.TryGetValue(Scope(requestId, gateId), out var observation) ? observation : null;
    }

    private void Append(CiAiCapabilityGateObservation observation)
    {
        var json = JsonSerializer.Serialize(observation, JsonOptions);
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
                throw new InvalidDataException("CiAi gate observation journal has an incomplete final record.");
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        string? line;
        var lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            CiAiCapabilityGateObservation observation;
            try
            {
                observation = JsonSerializer.Deserialize<CiAiCapabilityGateObservation>(line, JsonOptions)
                    ?? throw new InvalidDataException("Null capability observation.");
                observation.ValidateStructure();
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException)
            {
                throw new InvalidDataException($"CiAi gate observation journal record {lineNumber} is invalid.", exception);
            }

            var key = Scope(observation.RequestId, observation.GateId);
            if (_latest.TryGetValue(key, out var previous) &&
                (previous.State != CiAiCapabilityGateState.Waiting ||
                 observation.ObservedAt < previous.ObservedAt || !SameRun(previous, observation)))
                throw new InvalidDataException($"CiAi gate observation history conflicts at line {lineNumber}.");
            _latest[key] = observation;
        }
    }

    private static bool SameRun(CiAiCapabilityGateObservation left, CiAiCapabilityGateObservation right) =>
        left.RequestId == right.RequestId && left.OperationId == right.OperationId &&
        string.Equals(left.ConsumerRepository, right.ConsumerRepository, StringComparison.OrdinalIgnoreCase) &&
        left.GateId == right.GateId && left.ConsumerRunId == right.ConsumerRunId &&
        left.ConsumerRunAttempt == right.ConsumerRunAttempt && left.CandidateSha == right.CandidateSha &&
        string.Equals(left.ProviderRepository, right.ProviderRepository, StringComparison.OrdinalIgnoreCase) &&
        left.CapabilityVersion == right.CapabilityVersion;

    private static string Scope(string requestId, string gateId) => requestId + "\n" + gateId;
}

/// <summary>
/// Re-observes one capability leaf, persists the provider/consumer-bound result, then requests
/// composite-gate reevaluation. Exact replay re-emits the same idempotent transition for recovery.
/// </summary>
public static class CiAiCapabilityGateReevaluationCoordinator
{
    public static async Task<CiAiCapabilityGateReevaluationResult> ObserveAsync(
        JsonlCiAiRequestTaskMappingJournal requestJournal,
        JsonlCiAiCapabilityGateObservationJournal observationJournal,
        ICiAiCapabilityGateObserver observer,
        ICiAiGateReevaluationSink sink,
        string requestId,
        string gateId,
        CiAiCapabilityGatePolicyRegistry policyRegistry,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requestJournal);
        ArgumentNullException.ThrowIfNull(observationJournal);
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(policyRegistry);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentException.ThrowIfNullOrWhiteSpace(gateId);
        if (now == default)
            throw new ArgumentException("A current observation time is required.", nameof(now));

        var policy = policyRegistry.Resolve(gateId);
        var snapshot = requestJournal.GetActionable(requestId, now);
        var consumerBinding = snapshot.RunBinding!;
        var observation = await observer.ObserveAsync(
            snapshot.Mapping, consumerBinding, gateId, policy.ProviderRepository,
            policy.CapabilityVersion, cancellationToken).ConfigureAwait(false);

        // The observer may perform network and artifact work. Re-read the append-only request
        // journal after that await so cancellation cannot be bypassed by an earlier snapshot.
        var currentSnapshot = requestJournal.GetActionable(requestId, now);
        if (currentSnapshot != snapshot)
            throw new InvalidOperationException("CI request changed while capability evidence was being observed.");

        observation.ValidateAgainst(currentSnapshot.Mapping, currentSnapshot.RunBinding!, gateId,
            policy.ProviderRepository, policy.CapabilityVersion, now);

        // A valid PR candidate is useful diagnostic evidence but cannot satisfy a protected
        // dependency gate. Preserve it as Waiting until protected development-push evidence exists.
        if (policy.RequireProtectedPush && observation.State == CiAiCapabilityGateState.Satisfied &&
            !observation.IsProtectedPushEvidence)
            observation = observation with
            {
                State = CiAiCapabilityGateState.Waiting,
                ReasonCode = "devcap.protected-push-evidence-required"
            };

        var journalOutcome = observationJournal.Record(observation);
        if (journalOutcome == CiAiCapabilityGateJournalOutcome.Conflict)
            return new(CiAiCapabilityGateReevaluationOutcome.Conflict, observation);

        // Recheck immediately before the external sink. If cancellation raced with the durable
        // observation append, leave the observation as inert evidence and do not reevaluate.
        currentSnapshot = requestJournal.GetActionable(requestId, now);
        if (currentSnapshot != snapshot)
            throw new InvalidOperationException("CI request changed before capability-gate reevaluation.");

        var transitionId = CreateTransitionId(observation);
        var reevaluation = new CiAiGateReevaluationEvent(
            transitionId, snapshot.Mapping.RequestId, snapshot.Mapping.OperationId,
            snapshot.Mapping.TaskId, snapshot.Mapping.CorrelationId, snapshot.Mapping.Repository,
            snapshot.Mapping.CandidateSha, consumerBinding.RunId, consumerBinding.RunAttempt,
            gateId, observation.ProviderRepository, observation.ProviderSourceSha,
            observation.ProviderRunId, observation.ProviderRunAttempt, observation.CapabilityVersion,
            observation.IsProtectedPushEvidence, observation.State, observation.EvidenceSha256,
            observation.ReasonCode, observation.ObservedAt);

        await sink.ReevaluateAsync(reevaluation, cancellationToken).ConfigureAwait(false);
        return new(
            journalOutcome == CiAiCapabilityGateJournalOutcome.Duplicate
                ? CiAiCapabilityGateReevaluationOutcome.DuplicateReevaluated
                : CiAiCapabilityGateReevaluationOutcome.RecordedAndReevaluated,
            observation);
    }

    private static string CreateTransitionId(CiAiCapabilityGateObservation observation)
    {
        var canonical = string.Join("\n",
            observation.RequestId, observation.OperationId, observation.GateId,
            observation.ConsumerRepository.ToUpperInvariant(),
            observation.ConsumerRunId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            observation.ConsumerRunAttempt.ToString(System.Globalization.CultureInfo.InvariantCulture),
            observation.CandidateSha.ToLowerInvariant(),
            observation.ProviderRepository.ToUpperInvariant(),
            observation.ProviderSourceSha.ToLowerInvariant(),
            observation.ProviderRunId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            observation.ProviderRunAttempt.ToString(System.Globalization.CultureInfo.InvariantCulture),
            observation.CapabilityVersion, observation.IsProtectedPushEvidence ? "protected" : "candidate",
            observation.State.ToString(), observation.EvidenceSha256.ToLowerInvariant(),
            observation.ReasonCode ?? string.Empty);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}

public enum CiAiCapabilityGateReevaluationOutcome
{
    RecordedAndReevaluated,
    DuplicateReevaluated,
    Conflict
}

public sealed record CiAiCapabilityGateReevaluationResult(
    CiAiCapabilityGateReevaluationOutcome Outcome,
    CiAiCapabilityGateObservation Observation);
