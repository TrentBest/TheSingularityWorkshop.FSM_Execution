using System.Net;
using System.Security.Cryptography;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace TheSingularityWorkshop.Execution.Tests;

public sealed class CiAiArtifactRetrievalServiceTests
{
    [Fact]
    public async Task RetrievesVerifiesAndDurablyStagesExactManifestBytes()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("{\"contractVersion\":1}");
        using var directory = new TemporaryDirectory();
        var transport = new FakeTransport((uri, _) => Task.FromResult(new CiAiArtifactTransportResponse(
            HttpStatusCode.OK, uri, null, new MemoryStream(bytes), "application/json")));
        var service = new CiAiArtifactRetrievalService(transport, directory.Path);
        var now = DateTimeOffset.UtcNow;
        var manifest = CreateManifest(bytes, now);
        var result = await service.RetrieveAndStageAsync(manifest, Registration(), now);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), result.Sha256);
        Assert.Equal(bytes.Length, result.SizeBytes);
        Assert.Equal("application/json", result.MediaType);
        Assert.True(File.Exists(result.StagedPath));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result.StagedPath));
        Assert.Single(transport.RequestedUris);
    }

    [Fact]
    public async Task ValidatesEveryRedirectBeforeFollowingIt()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("{}");
        using var directory = new TemporaryDirectory();
        var transport = new FakeTransport((uri, _) => Task.FromResult(new CiAiArtifactTransportResponse(
            HttpStatusCode.Redirect, uri, new Uri("https://attacker.example.test/steal"), null)));
        var service = new CiAiArtifactRetrievalService(transport, directory.Path);
        var now = DateTimeOffset.UtcNow;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.RetrieveAndStageAsync(CreateManifest(bytes, now), Registration(), now));
        Assert.Single(transport.RequestedUris);
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    [Fact]
    public async Task RejectsOversizedResponseWithoutStagingPartialBytes()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("12345");
        using var directory = new TemporaryDirectory();
        var transport = new FakeTransport((uri, _) => Task.FromResult(new CiAiArtifactTransportResponse(
            HttpStatusCode.OK, uri, null, new MemoryStream(bytes), "application/json")));
        var service = new CiAiArtifactRetrievalService(transport, directory.Path);
        var now = DateTimeOffset.UtcNow;
        var manifest = CreateManifest(bytes[..4], now);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.RetrieveAndStageAsync(manifest, Registration(), now));
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    [Fact]
    public async Task RejectsDigestMismatchAndDoesNotStageArtifact()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("{\"ok\":true}");
        var manifestBytes = System.Text.Encoding.UTF8.GetBytes("{\"ok\":false}");
        using var directory = new TemporaryDirectory();
        var transport = new FakeTransport((uri, _) => Task.FromResult(new CiAiArtifactTransportResponse(
            HttpStatusCode.OK, uri, null, new MemoryStream(bytes), "application/json")));
        var service = new CiAiArtifactRetrievalService(transport, directory.Path);
        var now = DateTimeOffset.UtcNow;

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.RetrieveAndStageAsync(CreateManifest(manifestBytes, now), Registration(), now));
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    [Fact]
    public async Task RejectsManifestIdentityThatDoesNotMatchHostRegistrationBeforeNetworkAccess()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("{}");
        using var directory = new TemporaryDirectory();
        var transport = new FakeTransport((uri, _) => throw new InvalidOperationException("Transport must not be called."));
        var service = new CiAiArtifactRetrievalService(transport, directory.Path);
        var now = DateTimeOffset.UtcNow;
        var manifest = CreateManifest(bytes, now);
        var registration = Registration() with { ArtifactId = "different-artifact" };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.RetrieveAndStageAsync(manifest, registration, now));
        Assert.Empty(transport.RequestedUris);
    }

    private static ArtifactManifest CreateManifest(byte[] bytes, DateTimeOffset now) =>
        new(
            requestId: "request-1",
            operationId: "operation-1",
            idempotencyKey: "idempotency-1",
            providerRepository: "TrentBest/CiAi",
            capabilityId: "workflow-evidence",
            capabilityVersion: "1",
            implementationRevision: new string('a', 40),
            artifactId: "artifact-1",
            artifactVersion: "v1",
            sourceSha: new string('b', 40),
            digestAlgorithm: "SHA-256",
            digest: Convert.ToHexString(SHA256.HashData(bytes)),
            mediaType: "application/json",
            sizeBytes: bytes.Length,
            retrievalUri: new Uri("https://artifacts.example.test/immutable/artifact-1"),
            createdAt: now.AddMinutes(-1),
            expiresAt: now.AddMinutes(5),
            retentionClass: "workflow-evidence",
            clientIdentity: "execution-host");

    private static CiAiArtifactRetrievalRegistration Registration() =>
        new(
            "request-1",
            "operation-1",
            "idempotency-1",
            "TrentBest/CiAi",
            "execution-host",
            "artifact-1",
            "v1",
            new string('b', 40),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "https://artifacts.example.test" });

    private sealed class FakeTransport(
        Func<Uri, CancellationToken, Task<CiAiArtifactTransportResponse>> handler) : ICiAiArtifactTransport
    {
        public List<Uri> RequestedUris { get; } = [];

        public Task<CiAiArtifactTransportResponse> SendAsync(Uri uri, CancellationToken cancellationToken)
        {
            RequestedUris.Add(uri);
            return handler(uri, cancellationToken);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "ciai-artifact-tests-" + Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
