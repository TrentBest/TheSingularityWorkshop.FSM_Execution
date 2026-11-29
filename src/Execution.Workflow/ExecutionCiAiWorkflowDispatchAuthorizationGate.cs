using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Authenticated host context for one bounded revalidation. Implementations must authenticate
/// the authority and load the immutable request/authorization from host-owned durable state.
/// </summary>
public sealed record ExecutionCiAiDispatchAuthorizationContext(
    CiWorkflowDispatchAuthorizationSubject Subject,
    CiWorkflowDispatchAuthorization Authorization,
    string AuthenticatedAuthorityIdentity,
    IReadOnlySet<string> TrustedAuthorityIdentities);

public interface IExecutionCiAiDispatchAuthorizationContextProvider
{
    ValueTask<ExecutionCiAiDispatchAuthorizationContext> GetAsync(
        CiAiRequestTaskMapping mapping, CancellationToken cancellationToken);
}

/// <summary>
/// Must re-fetch the workflow definition and candidate ref from GitHub and authenticate the
/// provider response. It must not derive observation facts from the authorization or model output.
/// </summary>
public interface IExecutionCiAiDispatchHostObservationProvider
{
    ValueTask<CiWorkflowDispatchHostObservation> ObserveAsync(
        CiWorkflowDispatchAuthorizationSubject subject, CancellationToken cancellationToken);
}

/// <summary>Host-owned, cross-process one-shot authorization consumption.</summary>
public interface IExecutionCiAiDispatchAuthorizationReplayLedger
{
    IReadOnlySet<string> ReadConsumedAuthorizationIds();
    bool TryConsume(CiWorkflowDispatchAuthorization authorization, DateTimeOffset consumedAtUtc);
}

/// <summary>
/// Append-only host replay ledger. The exclusive lock serializes processes; every line is
/// flushed to disk before success is returned. Any partial, duplicate, reordered, or modified
/// history fails closed. Keep this file in persistent storage with restrictive filesystem ACLs.
/// </summary>
public sealed class FileExecutionCiAiDispatchAuthorizationReplayLedger
    : IExecutionCiAiDispatchAuthorizationReplayLedger
{
    private const string InitialDigest = "0000000000000000000000000000000000000000000000000000000000000000";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _path;

    public FileExecutionCiAiDispatchAuthorizationReplayLedger(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }

    public IReadOnlySet<string> ReadConsumedAuthorizationIds()
    {
        using var fileLock = AcquireLock();
        return new HashSet<string>(ReadAll().Select(entry => entry.Authorization.AuthorizationId), StringComparer.Ordinal);
    }

    public bool TryConsume(CiWorkflowDispatchAuthorization authorization, DateTimeOffset consumedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ValidateAuthorization(authorization, consumedAtUtc);
        using var fileLock = AcquireLock();
        var history = ReadAll();
        if (history.Any(entry => entry.Authorization.AuthorizationId == authorization.AuthorizationId))
            return false;

        var previous = history.Count == 0 ? InitialDigest : history[^1].RecordDigest;
        var entry = new LedgerEntry(authorization, consumedAtUtc.ToUniversalTime(), previous, string.Empty);
        entry = entry with { RecordDigest = Digest(entry) };
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry, JsonOptions) + "\n");
        using var output = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        output.Write(bytes);
        output.Flush(flushToDisk: true);
        return true;
    }

    private FileStream AcquireLock()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        return new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private List<LedgerEntry> ReadAll()
    {
        if (!File.Exists(_path)) return [];
        using var input = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (input.Length == 0) return [];
        if (input.Length > int.MaxValue) throw new InvalidDataException("Dispatch replay ledger exceeds the supported scan limit.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        if (bytes[^1] != (byte)'\n') throw new InvalidDataException("Dispatch replay ledger ends with an incomplete record.");

        var lines = StrictUtf8.GetString(bytes).Split('\n');
        var result = new List<LedgerEntry>(lines.Length - 1);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var previous = InitialDigest;
        foreach (var line in lines[..^1])
        {
            if (string.IsNullOrWhiteSpace(line)) throw new InvalidDataException("Dispatch replay ledger contains an empty record.");
            var entry = JsonSerializer.Deserialize<LedgerEntry>(line, JsonOptions)
                ?? throw new InvalidDataException("Dispatch replay ledger record is empty.");
            ValidateAuthorization(entry.Authorization, entry.ConsumedAtUtc);
            if (!ids.Add(entry.Authorization.AuthorizationId))
                throw new InvalidDataException("Dispatch replay ledger contains a duplicate authorization ID.");
            if (!string.Equals(entry.PreviousRecordDigest, previous, StringComparison.Ordinal) ||
                !string.Equals(entry.RecordDigest, Digest(entry), StringComparison.Ordinal))
                throw new InvalidDataException("Dispatch replay ledger integrity chain is invalid.");
            previous = entry.RecordDigest;
            result.Add(entry);
        }
        return result;
    }

    private static void ValidateAuthorization(CiWorkflowDispatchAuthorization authorization, DateTimeOffset consumedAtUtc)
    {
        if (!string.Equals(authorization.SchemaVersion, CiWorkflowDispatchAuthorizationEvaluator.ExpectedAuthorizationSchema, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(authorization.AuthorizationId) || authorization.AuthorizationId.Length > 128 ||
            string.IsNullOrWhiteSpace(authorization.AuthorityIdentity) ||
            authorization.RequestId is null || authorization.RequestDigest is not { Length: 64 } ||
            !authorization.RequestDigest.All(Uri.IsHexDigit) ||
            authorization.HostObservationDigest is not { Length: 64 } ||
            !authorization.HostObservationDigest.All(Uri.IsHexDigit) ||
            authorization.IssuedAtUtc > consumedAtUtc || authorization.ExpiresAtUtc <= consumedAtUtc)
            throw new InvalidDataException("Dispatch authorization cannot be durably consumed in its current state.");
    }

    private static string Digest(LedgerEntry entry)
    {
        var canonical = JsonSerializer.Serialize(entry.Authorization, JsonOptions) + "\n" +
            entry.ConsumedAtUtc.ToUniversalTime().ToString("O") + "\n" + entry.PreviousRecordDigest;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private sealed record LedgerEntry(
        CiWorkflowDispatchAuthorization Authorization,
        DateTimeOffset ConsumedAtUtc,
        string PreviousRecordDigest,
        string RecordDigest);
}

/// <summary>
/// Performs the CiAi authorization check at the last host-controlled point before the GitHub
/// workflow_dispatch POST. Provider state is re-observed, the authority is authenticated by the
/// host context provider, and the authorization ID is atomically consumed before network dispatch.
/// A lost/ambiguous POST is reconciled; this component never blindly retries a consumed ID.
/// </summary>
public sealed class ExecutionCiAiWorkflowDispatchAuthorizationGate
{
    private readonly IExecutionCiAiDispatchAuthorizationContextProvider _contexts;
    private readonly IExecutionCiAiDispatchHostObservationProvider _observations;
    private readonly IExecutionCiAiDispatchAuthorizationReplayLedger _ledger;
    private readonly TimeProvider _timeProvider;

    public ExecutionCiAiWorkflowDispatchAuthorizationGate(
        IExecutionCiAiDispatchAuthorizationContextProvider contexts,
        IExecutionCiAiDispatchHostObservationProvider observations,
        IExecutionCiAiDispatchAuthorizationReplayLedger ledger,
        TimeProvider? timeProvider = null)
    {
        _contexts = contexts ?? throw new ArgumentNullException(nameof(contexts));
        _observations = observations ?? throw new ArgumentNullException(nameof(observations));
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task AuthorizeAndConsumeAsync(CiAiRequestTaskMapping mapping, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        mapping.Validate();
        var context = await _contexts.GetAsync(mapping, cancellationToken).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(context);
        ValidateMappingBinding(mapping, context.Subject);

        var observation = await _observations.ObserveAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(observation);
        var now = _timeProvider.GetUtcNow();
        var decision = CiWorkflowDispatchAuthorizationEvaluator.Evaluate(
            context.Subject, context.Authorization, observation,
            context.AuthenticatedAuthorityIdentity, context.TrustedAuthorityIdentities,
            _ledger.ReadConsumedAuthorizationIds(), now);

        if (!decision.IsAuthorized)
            throw new UnauthorizedAccessException(
                "CiAi workflow dispatch authorization denied: " + string.Join(", ", decision.DenialCodes));

        // The ledger performs the cross-process atomic check-and-consume. It is deliberately
        // the final operation before the dispatcher's HTTP POST.
        if (!_ledger.TryConsume(context.Authorization, now))
            throw new UnauthorizedAccessException("CiAi workflow dispatch authorization was consumed concurrently or replayed.");
    }

    private static void ValidateMappingBinding(
        CiAiRequestTaskMapping mapping, CiWorkflowDispatchAuthorizationSubject subject)
    {
        if (!string.Equals(mapping.RequestId, subject.RequestId, StringComparison.Ordinal) ||
            !string.Equals(mapping.Repository, subject.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(mapping.WorkflowPath, subject.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(mapping.TrustedWorkflowRef, subject.WorkflowDefinitionRef, StringComparison.Ordinal) ||
            !string.Equals(mapping.TrustedWorkflowSha, subject.WorkflowDefinitionSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(mapping.CandidateRef, subject.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(mapping.CandidateSha, subject.CandidateSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Persisted dispatch mapping does not match the authorization subject.");
    }
}

/// <summary>Required production wrapper: the underlying dispatcher cannot be called without the gate.</summary>
public sealed class AuthorizedGitHubActionsCiAiWorkflowDispatcher : ICiAiWorkflowDispatcher
{
    private readonly GitHubActionsCiAiWorkflowDispatcher _inner;
    private readonly ExecutionCiAiWorkflowDispatchAuthorizationGate _gate;

    public AuthorizedGitHubActionsCiAiWorkflowDispatcher(
        GitHubActionsCiAiWorkflowDispatcher inner,
        ExecutionCiAiWorkflowDispatchAuthorizationGate gate)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
    }

    public Task DispatchAsync(CiAiRequestTaskMapping mapping, CancellationToken cancellationToken)
        => _inner.DispatchAsync(mapping, token => _gate.AuthorizeAndConsumeAsync(mapping, token), cancellationToken);
}
