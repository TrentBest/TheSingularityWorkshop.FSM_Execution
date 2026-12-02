namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Host-supplied authentication boundary for the CiAi artifact blob endpoints. Implementations
/// must validate signature, issuer, audience, expiry, sender identity, and the exact requested
/// scope before returning the registered identity. The token itself never enters this library.
/// </summary>
public interface ICiAiArtifactStorageAuthenticator
{
    ValueTask<string> AuthenticateAsync(string requiredScope, CancellationToken cancellationToken);
}

/// <summary>
/// Coordinates authenticated producer uploads and receiver downloads against the exact
/// persisted dispatch mapping. The underlying store is content-addressed and immutable.
/// </summary>
public sealed class CiAiArtifactStorageCoordinator
{
    public const string UploadScope = "ciai.artifacts.write";
    public const string DownloadScope = "ciai.artifacts.read";
    public const int MaximumArtifactBytes = 1024 * 1024;

    private readonly JsonlCiAiRequestTaskMappingJournal _mappings;
    private readonly IQuarantinedSupportingArtifactStore _store;
    private readonly ICiAiArtifactStorageAuthenticator _authenticator;
    private readonly string _receiverIdentity;

    public CiAiArtifactStorageCoordinator(
        JsonlCiAiRequestTaskMappingJournal mappings,
        IQuarantinedSupportingArtifactStore store,
        ICiAiArtifactStorageAuthenticator authenticator,
        string receiverIdentity)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator));
        ArgumentException.ThrowIfNullOrWhiteSpace(receiverIdentity);
        if (receiverIdentity.Length > 128 || receiverIdentity.Any(char.IsControl) ||
            receiverIdentity.Any(char.IsWhiteSpace))
            throw new ArgumentException("Receiver identity must be a bounded token-free identity.", nameof(receiverIdentity));
        _receiverIdentity = receiverIdentity;
    }

    /// <summary>
    /// Persists exact JSON bytes only for an active, exact-run-bound dispatch and its registered
    /// producer. Repeated uploads of identical bytes resolve to the same SHA-256 object.
    /// </summary>
    public async ValueTask<CiAiArtifactStoredReceipt> StoreAsync(
        string requestId,
        ReadOnlyMemory<byte> exactArtifactBytes,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        if (now == default)
            throw new ArgumentException("A current upload time is required.", nameof(now));
        if (exactArtifactBytes.IsEmpty || exactArtifactBytes.Length > MaximumArtifactBytes)
            throw new ArgumentOutOfRangeException(nameof(exactArtifactBytes),
                "CiAi artifacts must contain between one byte and one MiB.");

        var request = _mappings.GetActionable(requestId, now);
        if (request.Mapping.ExpiresAt <= now)
            throw new InvalidOperationException("The dispatch mapping has expired.");

        var sender = await _authenticator.AuthenticateAsync(UploadScope, cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(sender, request.Mapping.ProviderIdentity, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Artifact uploader is not the provider registered for this dispatch.");

        cancellationToken.ThrowIfCancellationRequested();
        var digest = _store.Put(exactArtifactBytes.Span);
        if (digest.Length != 64 || !digest.All(Uri.IsHexDigit))
            throw new InvalidDataException("Artifact store returned an invalid SHA-256 object identity.");

        return new CiAiArtifactStoredReceipt(
            requestId, digest.ToLowerInvariant(), exactArtifactBytes.Length, now, request.Mapping.ExpiresAt);
    }

    /// <summary>
    /// Returns bytes only to the configured receiver identity, while the exact dispatch mapping
    /// remains active. The content-addressed store independently verifies the object digest.
    /// </summary>
    public async ValueTask<byte[]> RetrieveAsync(
        string requestId,
        string sha256,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ValidateDigest(sha256);
        if (now == default)
            throw new ArgumentException("A current retrieval time is required.", nameof(now));

        _ = _mappings.GetActionable(requestId, now);
        var receiver = await _authenticator.AuthenticateAsync(DownloadScope, cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(receiver, _receiverIdentity, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Artifact download is restricted to the configured receiver identity.");

        cancellationToken.ThrowIfCancellationRequested();
        return _store.Get(sha256);
    }

    private static void ValidateDigest(string digest)
    {
        if (digest is null || digest.Length != 64 || !digest.All(Uri.IsHexDigit))
            throw new ArgumentException("Artifact identity must be a 64-character SHA-256 digest.", nameof(digest));
    }
}

/// <summary>
/// Durable upload receipt metadata. A receipt does not authorize lifecycle transitions;
/// the later authenticated notice and independent provider observation still do that.
/// </summary>
public sealed record CiAiArtifactStoredReceipt(
    string RequestId,
    string ArtifactId,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);
