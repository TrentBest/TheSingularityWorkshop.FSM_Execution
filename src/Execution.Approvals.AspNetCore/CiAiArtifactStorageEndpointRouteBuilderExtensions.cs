using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TheSingularityWorkshop.Execution;

namespace TheSingularityWorkshop.Execution.Approvals;

/// <summary>
/// Authenticated upload and retrieval endpoints for immutable CiAi JSON artifacts.
/// The host supplies the public HTTPS origin, coordinator, authenticator, mapping journal,
/// and durable content-addressed store; this adapter owns no credentials or persistence.
/// </summary>
public static class CiAiArtifactStorageEndpointRouteBuilderExtensions
{
    public const string DefaultRoute = "/api/v1/integrations/ciai/artifacts";
    private const string MediaType = "application/json";
    private const string ArtifactVersion = "initial";

    public static void MapCiAiArtifactStorage(
        this IEndpointRouteBuilder endpoints,
        Uri publicOrigin,
        string pattern = DefaultRoute)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(publicOrigin);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        if (!publicOrigin.IsAbsoluteUri ||
            !string.Equals(publicOrigin.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            publicOrigin.Port != 443 || publicOrigin.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(publicOrigin.UserInfo) ||
            !string.IsNullOrEmpty(publicOrigin.Query) ||
            !string.IsNullOrEmpty(publicOrigin.Fragment))
            throw new ArgumentException("CiAi artifact public origin must be a credential-free HTTPS origin on port 443.", nameof(publicOrigin));

        var route = pattern.TrimEnd('/');
        if (!route.StartsWith("/", StringComparison.Ordinal))
            throw new ArgumentException("CiAi artifact route must be an absolute path.", nameof(pattern));

        endpoints.MapPost(route + "/{requestId}",
            async (HttpContext context, string requestId, CiAiArtifactStorageCoordinator storage,
                CancellationToken cancellationToken) =>
            {
                var contentType = context.Request.ContentType;
                if (contentType is null ||
                    !string.Equals(contentType.Split(';', 2)[0].Trim(),
                        MediaType, StringComparison.OrdinalIgnoreCase))
                    return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (context.Request.ContentLength is > CiAiArtifactStorageCoordinator.MaximumArtifactBytes)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                byte[] body;
                try
                {
                    body = await ReadBoundedBodyAsync(context.Request.Body,
                        CiAiArtifactStorageCoordinator.MaximumArtifactBytes, cancellationToken).ConfigureAwait(false);
                }
                catch (InvalidDataException)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                try
                {
                    var now = DateTimeOffset.UtcNow;
                    var receipt = await storage.StoreAsync(requestId, body, now, cancellationToken)
                        .ConfigureAwait(false);
                    var retrievalUri = new Uri(publicOrigin,
                        route + "/" + Uri.EscapeDataString(requestId) + "/" + receipt.ArtifactId);
                    return Results.Json(new
                    {
                        requestId = receipt.RequestId,
                        artifactId = receipt.ArtifactId,
                        artifactVersion = ArtifactVersion,
                        digestAlgorithm = "SHA-256",
                        digest = receipt.ArtifactId,
                        mediaType = MediaType,
                        sizeBytes = receipt.SizeBytes,
                        retrievalUri = retrievalUri.AbsoluteUri,
                        createdAt = receipt.CreatedAt,
                        expiresAt = receipt.ExpiresAt
                    }, statusCode: StatusCodes.Status201Created);
                }
                catch (UnauthorizedAccessException)
                {
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);
                }
                catch (KeyNotFoundException)
                {
                    return Results.NotFound(new { error = "dispatch_mapping_not_found" });
                }
                catch (InvalidOperationException)
                {
                    return Results.StatusCode(StatusCodes.Status410Gone);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
                {
                    return Results.BadRequest(new { error = "invalid_artifact_upload" });
                }
            }).WithName("ExecutionUploadCiAiArtifact").WithTags("Execution", "ADP");

        endpoints.MapGet(route + "/{requestId}/{sha256}",
            async (string requestId, string sha256, CiAiArtifactStorageCoordinator storage,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var bytes = await storage.RetrieveAsync(
                        requestId, sha256, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
                    return Results.Bytes(bytes, MediaType);
                }
                catch (UnauthorizedAccessException)
                {
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);
                }
                catch (KeyNotFoundException)
                {
                    return Results.NotFound(new { error = "dispatch_mapping_not_found" });
                }
                catch (FileNotFoundException)
                {
                    return Results.NotFound(new { error = "artifact_not_found" });
                }
                catch (InvalidOperationException)
                {
                    return Results.StatusCode(StatusCodes.Status410Gone);
                }
                catch (ArgumentException)
                {
                    return Results.BadRequest(new { error = "invalid_artifact_identity" });
                }
            }).WithName("ExecutionDownloadCiAiArtifact").WithTags("Execution", "ADP");
    }

    private static async Task<byte[]> ReadBoundedBodyAsync(
        Stream body, int maximumBytes, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await body.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > maximumBytes)
                throw new InvalidDataException("CiAi artifact upload exceeds the one MiB limit.");
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        if (output.Length == 0)
            throw new InvalidDataException("CiAi artifact upload cannot be empty.");
        return output.ToArray();
    }
}
