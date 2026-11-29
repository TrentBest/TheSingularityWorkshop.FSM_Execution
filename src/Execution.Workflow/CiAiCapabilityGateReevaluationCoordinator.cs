using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TheSingularityWorkshop.Execution;

/// <summary>The normalized state returned only by a host adapter that completed CiAi evidence verification.</summary>
public enum CiAiCapabilityGateState
{
    Waiting,
    Satisfied,
    Blocked
}

/// <summary>
/// A complete observation of one capability leaf, bound to the persisted request and exact GitHub run.
/// EvidenceSha256 is the digest of the canonical, independently verified observation material.
/// </summary>
public sealed record CiAiCapabilityGateObservation(
    int SchemaVersion,
    string RequestId,
    string OperationId,
    string Repository,
    string GateId,
    long RunId,
    int RunAttempt,
    string CandidateSha,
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

        var repositoryParts = Repository?.Split('/') ?? Array.Empty<string>();
        if (SchemaVersion != CurrentSchemaVersion ||
            !Clean(RequestId) || !Clean(OperationId) ||
            repositoryParts.Length != 2 || repositoryParts.Any(part => !Clean(part, 100)) ||
            !Clean(GateId) || RunId <= 0 || RunAttempt <= 0 ||
            CandidateSha is not { Length: 40 } || !CandidateSha.All(Uri.IsHexDigit) ||
            !Enum.IsDefined(State) || EvidenceSha256 is not { Length: 64 } ||
            !EvidenceSha256.All(Uri.IsHexDigit) ||
            (ReasonCode is not null && !Clean(ReasonCode, 128)) ||
            ObservedAt == default)
            throw new ArgumentException("CiAi capability observation fields are malformed.");
        return this;
    }

    public CiAiCapabilityGateObservation ValidateAgainst(
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding,
        string expectedGateId,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedGateId);
        if (now == default || SchemaVersion != CurrentSchemaVersion ||
            RequestId != mapping.RequestId || OperationId != mapping.OperationId ||
            !string.Equals(Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            GateId != expectedGateId || RunId != binding.RunId || RunAttempt != binding.RunAttempt ||
            !string.Equals(CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !Enum.IsDefined(State) || ObservedAt == default ||
            ObservedAt < binding.BoundAt || ObservedAt > now ||
            EvidenceSha256 is not { Length: 64 } || !EvidenceSha256.All(Uri.IsHexDigit) ||
            (ReasonCode is not null && (ReasonCode.Length > 128 || ReasonCode.Any(char.IsControl))))
            throw new InvalidOperationException("CiAi capability observation does not match the persisted request and exact run binding.");
        return this;
    }
}

/// <summary>
/// Host adapter contract. Implementations must call the CiAi exact-SHA observer, including envelope,
/// TRX/provenance, provider ZIP bytes, and exact-source blob verification. Callback fields and provider
/// self-reported booleans are not verification inputs.
/// </summary>
public interface ICiAiCapabilityGateObserver
{
    Task<CiAiCapabilityGateObservation> ObserveAsync(
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding,
        string gateId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Idempotent sink that schedules deterministic composite-gate reevaluation. It must not allocate an
/// LLM turn, dispatch a workflow, or grant repository authority. TransitionId is the idempotency key.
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
    string GateId,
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
/// Append-only, single-process observation journal. Waiting may be refreshed; Satisfied and Blocked
/// are terminal for an immutable run binding. Replays fail closed on discontinuous history.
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
            else if (observation.SchemaVersion != CiAiCapabilityGateObservation.CurrentSchemaVersion)
            {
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
            if (_latest.TryGetValue(key, out var previous))
            {
                if (previous.State != CiAiCapabilityGateState.Waiting ||
                    observation.ObservedAt < previous.ObservedAt || !SameRun(previous, observation))
                    throw new InvalidDataException($"CiAi gate observation history conflicts at line {lineNumber}.");
            }
            _latest[key] = observation;
        }
    }

    private static bool SameRun(CiAiCapabilityGateObservation left, CiAiCapabilityGateObservation right) =>
        left.RequestId == right.RequestId && left.OperationId == right.OperationId &&
        string.Equals(left.Repository, right.Repository, StringComparison.OrdinalIgnoreCase) &&
        left.GateId == right.GateId && left.RunId == right.RunId &&
        left.RunAttempt == right.RunAttempt && left.CandidateSha == right.CandidateSha;

    private static string Scope(string requestId, string gateId) => requestId + "\n" + gateId;
}

/// <summary>
/// Re-observes a bound capability leaf and requests composite-gate reevaluation only after the
/// verified observation is durably recorded. Replaying an exact observation replays the same
/// idempotent sink event, covering a crash between journal append and sink delivery.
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
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requestJournal);
        ArgumentNullException.ThrowIfNull(observationJournal);
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentException.ThrowIfNullOrWhiteSpace(gateId);
        if (now == default)
            throw new ArgumentException("A current observation time is required.", nameof(now));

        var snapshot = requestJournal.GetActionable(requestId, now);
        var binding = snapshot.RunBinding!;
        var observation = await observer.ObserveAsync(
            snapshot.Mapping, binding, gateId, cancellationToken).ConfigureAwait(false);
        observation.ValidateAgainst(snapshot.Mapping, binding, gateId, now);

        var journalOutcome = observationJournal.Record(observation);
        if (journalOutcome == CiAiCapabilityGateJournalOutcome.Conflict)
            return new(CiAiCapabilityGateReevaluationOutcome.Conflict, observation);

        var transitionId = CreateTransitionId(observation);
        var reevaluation = new CiAiGateReevaluationEvent(
            transitionId, snapshot.Mapping.RequestId, snapshot.Mapping.OperationId,
            snapshot.Mapping.TaskId, snapshot.Mapping.CorrelationId, gateId,
            observation.State, observation.EvidenceSha256, observation.ReasonCode, observation.ObservedAt);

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
            observation.RunId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            observation.RunAttempt.ToString(System.Globalization.CultureInfo.InvariantCulture),
            observation.CandidateSha.ToLowerInvariant(), observation.State.ToString(),
            observation.EvidenceSha256.ToLowerInvariant());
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
