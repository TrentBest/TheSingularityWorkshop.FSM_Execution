using System.Net;
using System.Security.Cryptography;
using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Host-provided transport for one HTTP exchange. Implementations MUST disable automatic
/// redirects and enforce host network policy (including blocking loopback, private,
/// link-local, and reserved destination IPs after DNS resolution) before connecting.
/// This library deliberately does not provide a generic HttpClient adapter.
/// </summary>
public interface ICiAiArtifactTransport
{
    Task<CiAiArtifactTransportResponse> SendAsync(Uri uri, CancellationToken cancellationToken);
}

/// <summary>A single response hop; the caller owns and disposes Content.</summary>
public sealed record CiAiArtifactTransportResponse(
    HttpStatusCode StatusCode,
    Uri ResponseUri,
    Uri? RedirectLocation,
    Stream? Content,
    string? MediaType = null) : IAsyncDisposable
{
    public ValueTask DisposeAsync()
    {
        return Content is IAsyncDisposable asyncDisposable
            ? asyncDisposable.DisposeAsync()
            : DisposeSynchronously();

        ValueTask DisposeSynchronously()
        {
            Content?.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Host-registered identity and origin policy captured when the request is created.</summary>
public sealed record CiAiArtifactRetrievalRegistration(
    string RequestId,
    string OperationId,
    string IdempotencyKey,
    string ProviderRepository,
    string ClientIdentity,
    string ArtifactId,
    string ArtifactVersion,
    string SourceSha,
    IReadOnlySet<string> AllowedHttpsOrigins)
{
    public void Validate()
    {
        Require(RequestId, nameof(RequestId));
        Require(OperationId, nameof(OperationId));
        Require(IdempotencyKey, nameof(IdempotencyKey));
        Require(ProviderRepository, nameof(ProviderRepository));
        Require(ClientIdentity, nameof(ClientIdentity));
        Require(ArtifactId, nameof(ArtifactId));
        Require(ArtifactVersion, nameof(ArtifactVersion));
        Require(SourceSha, nameof(SourceSha));
        ArgumentNullException.ThrowIfNull(AllowedHttpsOrigins);
        if (AllowedHttpsOrigins.Count is < 1 or > 16)
            throw new ArgumentException("One to sixteen provider origins must be registered.", nameof(AllowedHttpsOrigins));
        foreach (var origin in AllowedHttpsOrigins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
                !string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath != "/" ||
                !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
                !string.Equals(uri.GetLeftPart(UriPartial.Authority), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Registered origins must be canonical HTTPS origins on port 443.", nameof(AllowedHttpsOrigins));
        }
    }

    private static void Require(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256 || value.Any(char.IsControl))
            throw new ArgumentException("Retrieval registration identity is invalid.", name);
    }
}

/// <summary>Durably staged, digest-verified artifact bytes. Parsing is a separate operation.</summary>
public sealed record CiAiVerifiedArtifact(
    string RequestId,
    string OperationId,
    string ProviderRepository,
    string ArtifactId,
    string ArtifactVersion,
    string Sha256,
    long SizeBytes,
    string MediaType,
    string StagedPath,
    DateTimeOffset VerifiedAt);

/// <summary>
/// Pulls an immutable CiAi artifact only after the notice has been durably accepted.
/// Every redirect hop is checked against request-time host registration before it is
/// handed to the host transport. Bytes are bounded, hashed, flushed, and atomically
/// staged before a caller is permitted to parse them.
/// </summary>
public sealed class CiAiArtifactRetrievalService
{
    public const long MaximumArtifactBytes = 16L * 1024 * 1024;
    public const int MaximumRedirects = 3;
    public static readonly TimeSpan RetrievalDeadline = TimeSpan.FromSeconds(60);

    private static readonly HashSet<HttpStatusCode> RedirectStatuses =
    [
        HttpStatusCode.MovedPermanently,
        HttpStatusCode.Found,
        HttpStatusCode.SeeOther,
        HttpStatusCode.TemporaryRedirect,
        HttpStatusCode.PermanentRedirect
    ];

    private readonly ICiAiArtifactTransport _transport;
    private readonly string _stagingDirectory;

    public CiAiArtifactRetrievalService(ICiAiArtifactTransport transport, string hostOwnedStagingDirectory)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostOwnedStagingDirectory);
        _transport = transport;
        _stagingDirectory = Path.GetFullPath(hostOwnedStagingDirectory);
        Directory.CreateDirectory(_stagingDirectory);
    }

    public async Task<CiAiVerifiedArtifact> RetrieveAndStageAsync(
        ArtifactManifest manifest,
        CiAiArtifactRetrievalRegistration registration,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(registration);
        registration.Validate();
        if (now == default || now < manifest.CreatedAt || now >= manifest.ExpiresAt)
            throw new InvalidOperationException("Artifact is outside its registered availability window.");
        ValidateManifestBinding(manifest, registration);
        if (manifest.SizeBytes is < 1 or > MaximumArtifactBytes)
            throw new InvalidDataException("Artifact size must be between one byte and the 16 MiB hard ceiling.");
        if (!string.Equals(manifest.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Only application/json artifacts are accepted by this contract.");
        if (!string.Equals(manifest.DigestAlgorithm, "SHA-256", StringComparison.Ordinal))
            throw new InvalidDataException("Only SHA-256 artifact digests are accepted.");
        var initialUri = manifest.RetrievalUri;
        ValidateRetrievalUri(initialUri, registration.AllowedHttpsOrigins);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(RetrievalDeadline);
        var temporaryPath = Path.Combine(_stagingDirectory, $".{Guid.NewGuid():N}.partial");
        try
        {
            await using var output = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete,
                bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.WriteThrough);

            var response = await SendFollowingValidatedRedirectsAsync(
                initialUri, registration.AllowedHttpsOrigins, deadline.Token).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                if (response.StatusCode != HttpStatusCode.OK || response.Content is null)
                    throw new HttpRequestException($"Artifact provider returned unexpected status {(int)response.StatusCode}.");
                var mediaType = response.MediaType;
                if (!string.IsNullOrWhiteSpace(mediaType) &&
                    !string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Artifact response media type does not match application/json.");

                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long total = 0;
                while (true)
                {
                    var read = await response.Content.ReadAsync(buffer, deadline.Token).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    total = checked(total + read);
                    if (total > MaximumArtifactBytes || total > manifest.SizeBytes)
                        throw new InvalidDataException("Artifact response exceeded its declared size or the 16 MiB hard ceiling.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), deadline.Token).ConfigureAwait(false);
                }

                if (total != manifest.SizeBytes)
                    throw new InvalidDataException("Artifact byte count does not match the immutable manifest.");
                var digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(digest), Convert.FromHexString(manifest.Digest)))
                    throw new InvalidDataException("Artifact SHA-256 does not match the immutable manifest.");

                await output.FlushAsync(deadline.Token).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
                var finalPath = Path.Combine(_stagingDirectory, digest + ".artifact");
                try
                {
                    File.Move(temporaryPath, finalPath, overwrite: false);
                }
                catch (IOException) when (File.Exists(finalPath))
                {
                    // Content-addressed retries are idempotent only if the existing bytes
                    // independently match the digest and exact declared size.
                    await VerifyExistingStageAsync(finalPath, digest, total, deadline.Token).ConfigureAwait(false);
                    File.Delete(temporaryPath);
                }

                return new CiAiVerifiedArtifact(
                    manifest.RequestId, manifest.OperationId, manifest.ProviderRepository,
                    manifest.ArtifactId, manifest.ArtifactVersion, digest, total,
                    "application/json", finalPath, now);
            }
        }
        catch
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            throw;
        }
    }

    private async Task<CiAiArtifactTransportResponse> SendFollowingValidatedRedirectsAsync(
        Uri initialUri,
        IReadOnlySet<string> allowedOrigins,
        CancellationToken cancellationToken)
    {
        var current = initialUri;
        for (var redirect = 0; ; redirect++)
        {
            ValidateRetrievalUri(current, allowedOrigins);
            var response = await _transport.SendAsync(current, cancellationToken).ConfigureAwait(false);
            if (!RedirectStatuses.Contains(response.StatusCode))
            {
                if (!response.ResponseUri.Equals(current))
                {
                    await response.DisposeAsync().ConfigureAwait(false);
                    throw new InvalidDataException("Transport response URI differs from the validated request URI.");
                }
                return response;
            }

            var location = response.RedirectLocation;
            await response.DisposeAsync().ConfigureAwait(false);
            if (redirect >= MaximumRedirects || location is null)
                throw new InvalidDataException("Artifact redirect chain is missing a location or exceeds the redirect limit.");
            if (!Uri.TryCreate(current, location, out var next))
                throw new InvalidDataException("Artifact provider returned an invalid redirect URI.");
            ValidateRetrievalUri(next, allowedOrigins);
            current = next;
        }
    }

    private static void ValidateRetrievalUri(Uri uri, IReadOnlySet<string> allowedOrigins)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            !allowedOrigins.Any(origin => string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException("Artifact URI is not an approved HTTPS origin for this request.");
    }

    private static void ValidateManifestBinding(
        ArtifactManifest manifest,
        CiAiArtifactRetrievalRegistration registration)
    {
        if (!string.Equals(manifest.RequestId, registration.RequestId, StringComparison.Ordinal) ||
            !string.Equals(manifest.OperationId, registration.OperationId, StringComparison.Ordinal) ||
            !string.Equals(manifest.IdempotencyKey, registration.IdempotencyKey, StringComparison.Ordinal) ||
            !string.Equals(manifest.ProviderRepository, registration.ProviderRepository, StringComparison.Ordinal) ||
            !string.Equals(manifest.ClientIdentity, registration.ClientIdentity, StringComparison.Ordinal) ||
            !string.Equals(manifest.ArtifactId, registration.ArtifactId, StringComparison.Ordinal) ||
            !string.Equals(manifest.ArtifactVersion, registration.ArtifactVersion, StringComparison.Ordinal) ||
            !string.Equals(manifest.SourceSha, registration.SourceSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Artifact manifest identity does not match the host's persisted request registration.");
    }

    private static async Task VerifyExistingStageAsync(
        string path, string expectedDigest, long expectedSize, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (info.Length != expectedSize)
            throw new InvalidDataException("Existing content-addressed artifact has a conflicting size.");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            hash.AppendData(buffer, 0, read);
        }
        var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(actual), Convert.FromHexString(expectedDigest)))
            throw new InvalidDataException("Existing content-addressed artifact failed digest verification.");
    }
}
