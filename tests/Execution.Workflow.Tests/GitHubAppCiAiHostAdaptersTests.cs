using System.Security.Cryptography;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class GitHubAppCiAiHostAdaptersTests
{
    [Fact]
    public void CompositionSharesOneCredentialProviderAcrossDispatchAndObservationAdapters()
    {
        using var appKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = new HttpClient(new NoNetworkHandler());
        var profile = new CiWorkflowObserverProfile(
            "execution-fsm-api-probe-v1",
            ".github/workflows/execution-fsm-api-probe.yml",
            "ciai-workflow-provenance-{attempt}",
            "ciai-test-results-{attempt}",
            "workflow-provenance.json",
            "results.trx",
            "GitHub Actions",
            "fsm-api-proof",
            "Build, execute, and capture state evidence");

        var adapters = GitHubAppCiAiHostAdapters.Create(
            client,
            new TestConfiguration("12345", appKey.ExportPkcs8PrivateKeyPem(), "98765"),
            profile);

        Assert.IsAssignableFrom<IGitHubActionsReadCredentialProvider>(adapters.Credentials);
        Assert.IsAssignableFrom<IGitHubActionsWorkflowDispatchCredentialProvider>(adapters.Credentials);
        Assert.NotNull(adapters.WorkflowDefinitionReader);
        Assert.NotNull(adapters.DispatchObservationProvider);
        Assert.NotNull(adapters.WorkflowDispatcher);
    }

    private sealed class TestConfiguration(string appId, string privateKeyPem, string installationId)
        : IGitHubAppInstallationConfiguration
    {
        public string AppId => appId;
        public string PrivateKeyPem => privateKeyPem;
        public string GetInstallationId(string repository) => installationId;
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Composition test must not perform network I/O.");
    }
}
