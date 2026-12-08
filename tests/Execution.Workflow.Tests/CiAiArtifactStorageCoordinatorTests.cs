using System.Security.Cryptography;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CiAiArtifactStorageCoordinatorTests
{
    private static readonly DateTimeOffset Created = DateTimeOffset.Parse("2026-10-31T10:00:00Z");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-31T10:30:00Z");
    private const string Repository = "owner/repo";
    private const string CandidateSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string WorkflowSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string EventSha = "dddddddddddddddddddddddddddddddddddddddd";

    private sealed class FixedAuthenticator(string identity) : ICiAiArtifactStorageAuthenticator
    {
        public string? LastScope { get; private set; }

        public ValueTask<string> AuthenticateAsync(string requiredScope, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastScope = requiredScope;
            return ValueTask.FromResult(identity);
        }
    }

    [Fact]
    public async Task ExactProducerCanUploadAndOnlyConfiguredReceiverCanRetrieve()
    {
        using var directory = new TemporaryDirectory();
        var mappings = CreateMappingJournal(Path.Combine(directory.Path, "mappings.jsonl"));
        var store = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(directory.Path, "artifacts"));
        var producerAuth = new FixedAuthenticator("ciai-production");
        var producer = new CiAiArtifactStorageCoordinator(
            mappings, store, producerAuth, new Uri("https://artifacts.example.test/"), "foundry-production");
        var bytes = System.Text.Encoding.UTF8.GetBytes("{\"schema\":\"ciai.workflow-evidence\"}");

        var receipt = await producer.StoreAsync("request-1", bytes, Now);
        var expectedDigest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        Assert.Equal(expectedDigest, receipt.Digest);
        Assert.Equal(64, receipt.ArtifactId.Length);
        Assert.NotEqual(expectedDigest, receipt.ArtifactId);
        Assert.Equal(bytes.Length, receipt.SizeBytes);
        Assert.Equal(Now, receipt.CreatedAt);
        Assert.Equal(Created.AddHours(2), receipt.ExpiresAt);
        Assert.Equal(CiAiArtifactStorageCoordinator.UploadScope, producerAuth.LastScope);

        var receiverAuth = new FixedAuthenticator("foundry-production");
        var receiver = new CiAiArtifactStorageCoordinator(
            mappings, store, receiverAuth, new Uri("https://artifacts.example.test/"), "foundry-production");
        var retrieved = await receiver.RetrieveAsync("request-1", receipt.ArtifactId, Now.AddMinutes(1));

        Assert.Equal(bytes, retrieved);
        Assert.Equal(CiAiArtifactStorageCoordinator.DownloadScope, receiverAuth.LastScope);
    }

    [Fact]
    public async Task RejectsUploaderThatDoesNotMatchPersistedProviderIdentity()
    {
        using var directory = new TemporaryDirectory();
        var mappings = CreateMappingJournal(Path.Combine(directory.Path, "mappings.jsonl"));
        var store = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(directory.Path, "artifacts"));
        var coordinator = new CiAiArtifactStorageCoordinator(
            mappings, store, new FixedAuthenticator("unregistered-provider"), new Uri("https://artifacts.example.test/"), "foundry-production");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            coordinator.StoreAsync("request-1", new byte[] { 1, 2, 3 }, Now).AsTask());
    }

    [Fact]
    public async Task RejectsDownloaderThatDoesNotMatchConfiguredReceiverIdentity()
    {
        using var directory = new TemporaryDirectory();
        var mappings = CreateMappingJournal(Path.Combine(directory.Path, "mappings.jsonl"));
        var store = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(directory.Path, "artifacts"));
        var producer = new CiAiArtifactStorageCoordinator(
            mappings, store, new FixedAuthenticator("ciai-production"), new Uri("https://artifacts.example.test/"), "foundry-production");
        var receipt = await producer.StoreAsync("request-1", new byte[] { 1, 2, 3 }, Now);
        var untrustedReceiver = new CiAiArtifactStorageCoordinator(
            mappings, store, new FixedAuthenticator("other-receiver"), new Uri("https://artifacts.example.test/"), "foundry-production");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            untrustedReceiver.RetrieveAsync("request-1", receipt.ArtifactId, Now).AsTask());
    }

    [Fact]
    public async Task RejectsExpiredDispatchBeforeAuthenticationOrStorage()
    {
        using var directory = new TemporaryDirectory();
        var mappings = CreateMappingJournal(Path.Combine(directory.Path, "mappings.jsonl"));
        var store = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(directory.Path, "artifacts"));
        var auth = new FixedAuthenticator("ciai-production");
        var coordinator = new CiAiArtifactStorageCoordinator(
            mappings, store, auth, new Uri("https://artifacts.example.test/"), "foundry-production");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.StoreAsync("request-1", new byte[] { 1 }, Created.AddHours(2).AddTicks(1)).AsTask());
        Assert.Null(auth.LastScope);
    }

    [Fact]
    public async Task RejectsPersistedMappingForDifferentArtifactOriginBeforeAuthentication()
    {
        using var directory = new TemporaryDirectory();
        var mappings = CreateMappingJournal(Path.Combine(directory.Path, "mappings.jsonl"));
        var store = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(directory.Path, "artifacts"));
        var auth = new FixedAuthenticator("ciai-production");
        var coordinator = new CiAiArtifactStorageCoordinator(
            mappings, store, auth, new Uri("https://other.example.test/"), "foundry-production");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.StoreAsync("request-1", new byte[] { 1, 2, 3 }, Now).AsTask());
        Assert.Null(auth.LastScope);
    }

    [Fact]
    public async Task RejectsEmptyAndOversizedPayloadsBeforeAuthentication()
    {
        using var directory = new TemporaryDirectory();
        var mappings = CreateMappingJournal(Path.Combine(directory.Path, "mappings.jsonl"));
        var store = new FileSystemQuarantinedSupportingArtifactStore(Path.Combine(directory.Path, "artifacts"));
        var auth = new FixedAuthenticator("ciai-production");
        var coordinator = new CiAiArtifactStorageCoordinator(
            mappings, store, auth, new Uri("https://artifacts.example.test/"), "foundry-production");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            coordinator.StoreAsync("request-1", ReadOnlyMemory<byte>.Empty, Now).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            coordinator.StoreAsync("request-1", new byte[CiAiArtifactStorageCoordinator.MaximumArtifactBytes + 1], Now).AsTask());
        Assert.Null(auth.LastScope);
    }

    private static JsonlCiAiRequestTaskMappingJournal CreateMappingJournal(string path)
    {
        var journal = new JsonlCiAiRequestTaskMappingJournal(path);
        var mapping = new CiAiRequestTaskMapping(
            1, "request-1", "operation-1", "idempotency-1", "task-1", "correlation-1",
            Repository, "refs/heads/work/task-1", CandidateSha, ".github/workflows/ci.yml",
            "refs/heads/development", WorkflowSha,
            "Build and test", "resolve", "verify", "ciai-production",
            "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", Created, Created.AddHours(2),
            TrustedEventSha: EventSha).Validate();
        journal.CreateDispatchIntent(mapping);
        journal.BindRun("request-1", new CiAiDispatchRunBinding(
            123456789, 1, Repository, ".github/workflows/ci.yml",
            "refs/heads/development", WorkflowSha,
            "refs/heads/work/task-1", CandidateSha, "workflow_dispatch",
            Created.AddMinutes(5), EventSha), Created.AddMinutes(5));
        return journal;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "CiAiArtifactStorage." + Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (DirectoryNotFoundException) { }
        }
    }
}
