using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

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
/// persisted dispatch mapping. Content is stored in a content-addressed envelope that binds
/// each object to its request ID, preventing cross-request digest substitution.
/// </summary>
public sealed class CiAiArtifactStorageCoordinator
{
    public const string UploadScope = "ciai.artifacts.write";
    public const string DownloadScope = "ciai.artifacts.read";
    public const int MaximumArtifactBytes = 1024 * 1024;
    private static readonly byte[] EnvelopeMagic = Encoding.ASCII.GetBytes("CIAIARTF");
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly JsonlCiAiRequestTaskMappingJournal _mappings;
    private readonly IQuarantinedSupportingArtifactStore _store;
    private readonly ICiAiArtifactStorageAuthenticator _authenticator;
    private readonly string _receiverIdentity;

    public CiAiArtifactStorageCoordinator(
        JsonlCiAiRequestTaskMappingJournal mappings,
        IQuarantinedSupportingArtifactStore store,
        ICiAiArtifactStorageAuthenticator authenticator,
        Uri publicOrigin,
        string receiverIdentity)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator));
        ArgumentNullException.ThrowIfNull(publicOrigin);
        if (!publicOrigin.IsAbsoluteUri ||
            !string.Equals(publicOrigin.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            publicOrigin.Port != 443 || publicOrigin.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(publicOrigin.UserInfo) ||
            !string.IsNullOrEmpty(publicOrigin.Query) ||
            !string.IsNullOrEmpty(publicOrigin.Fragment))
            throw new ArgumentException("Artifact public origin must be a credential-free HTTPS origin on port 443.", nameof(publicOrigin));
        PublicOrigin = publicOrigin;
        ArgumentException.ThrowIfNullOrWhiteSpace(receiverIdentity);
        if (receiverIdentity.Length > 128 || receiverIdentity.Any(char.IsControl) ||
            receiverIdentity.Any(char.IsWhiteSpace))
            throw new ArgumentException("Receiver identity must be a bounded token-free identity.", nameof(receiverIdentity));
        _receiverIdentity = receiverIdentity;
    }

    /// <summary>Configured HTTPS origin used to construct and validate retrieval URIs.</summary>
    public Uri PublicOrigin { get; }

    /// <summary>
    /// Persists exact JSON bytes only for an active, exact-run-bound dispatch and its registered
    /// producer. The returned artifact ID addresses a request-bound envelope; Digest identifies
    /// the exact JSON bytes that the consumer will verify after retrieval.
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
        EnsureArtifactOriginMatches(request.Mapping.ArtifactOrigin);

        var sender = await _authenticator.AuthenticateAsync(UploadScope, cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(sender, request.Mapping.ProviderIdentity, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Artifact uploader is not the provider registered for this dispatch.");

        cancellationToken.ThrowIfCancellationRequested();
        var digest = Convert.ToHexString(SHA256.HashData(exactArtifactBytes.Span)).ToLowerInvariant();
        var envelope = EncodeEnvelope(requestId, exactArtifactBytes.Span);
        var artifactId = _store.Put(envelope);
        ValidateDigest(artifactId, nameof(artifactId));

        return new CiAiArtifactStoredReceipt(
            requestId, artifactId.ToLowerInvariant(), digest, exactArtifactBytes.Length,
            now, request.Mapping.ExpiresAt);
    }

    /// <summary>
    /// Returns bytes only to the configured receiver identity, while the exact dispatch mapping
    /// remains active. The content-addressed envelope is checked against requestId before its
    /// payload is returned; the downstream retrieval coordinator verifies the payload digest.
    /// </summary>
    public async ValueTask<byte[]> RetrieveAsync(
        string requestId,
        string artifactId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ValidateDigest(artifactId, nameof(artifactId));
        if (now == default)
            throw new ArgumentException("A current retrieval time is required.", nameof(now));

        var request = _mappings.GetActionable(requestId, now);
        if (request.Mapping.ExpiresAt <= now)
            throw new InvalidOperationException("The dispatch mapping has expired.");
        EnsureArtifactOriginMatches(request.Mapping.ArtifactOrigin);
        var receiver = await _authenticator.AuthenticateAsync(DownloadScope, cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(receiver, _receiverIdentity, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Artifact download is restricted to the configured receiver identity.");

        cancellationToken.ThrowIfCancellationRequested();
        var envelope = _store.Get(artifactId);
        return DecodeEnvelope(requestId, envelope);
    }

    private static byte[] EncodeEnvelope(string requestId, ReadOnlySpan<byte> payload)
    {
        var requestBytes = Encoding.UTF8.GetBytes(requestId);
        var result = new byte[checked(EnvelopeMagic.Length + 4 + 4 + requestBytes.Length + payload.Length)];
        EnvelopeMagic.CopyTo(result, 0);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8, 4), requestBytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12, 4), payload.Length);
        requestBytes.CopyTo(result, 16);
        payload.CopyTo(result.AsSpan(16 + requestBytes.Length));
        return result;
    }

    private static byte[] DecodeEnvelope(string expectedRequestId, ReadOnlySpan<byte> envelope)
    {
        if (envelope.Length < 16 || !envelope[..8].SequenceEqual(EnvelopeMagic))
            throw new InvalidDataException("CiAi artifact envelope header is invalid.");
        var requestLength = BinaryPrimitives.ReadInt32LittleEndian(envelope.Slice(8, 4));
        var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(envelope.Slice(12, 4));
        if (requestLength is < 1 or > 128 || payloadLength is < 1 or > MaximumArtifactBytes ||
            envelope.Length != 16L + requestLength + payloadLength)
            throw new InvalidDataException("CiAi artifact envelope lengths are invalid.");

        string actualRequestId;
        try
        {
            actualRequestId = StrictUtf8.GetString(envelope.Slice(16, requestLength));
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("CiAi artifact envelope request identity is not valid UTF-8.", exception);
        }
        if (!string.Equals(actualRequestId, expectedRequestId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("CiAi artifact object is bound to a different dispatch request.");

        return envelope.Slice(16 + requestLength, payloadLength).ToArray();
    }

    private void EnsureArtifactOriginMatches(string mappingOrigin)
    {
        if (!Uri.TryCreate(mappingOrigin, UriKind.Absolute, out var parsed) ||
            !string.Equals(parsed.GetLeftPart(UriPartial.Authority),
                PublicOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Persisted dispatch artifact origin does not match this ServerApp host.");
    }

    private static void ValidateDigest(string digest, string parameterName)
    {
        if (digest is null || digest.Length != 64 || !digest.All(Uri.IsHexDigit))
            throw new ArgumentException("Artifact identity must be a 64-character SHA-256 digest.", parameterName);
    }
}

/// <summary>
/// Durable upload receipt metadata. ArtifactId addresses the request-bound storage envelope;
/// Digest is the SHA-256 of the exact canonical JSON payload.
/// </summary>
public sealed record CiAiArtifactStoredReceipt(
    string RequestId,
    string ArtifactId,
    string Digest,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);
