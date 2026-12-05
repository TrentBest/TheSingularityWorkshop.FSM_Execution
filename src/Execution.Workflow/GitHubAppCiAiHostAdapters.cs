using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// GitHub-specific adapters that share one repository-scoped App credential provider.
/// The caller supplies the HTTPS client configured with automatic redirects and proxies disabled.
/// The returned dispatcher must still be wrapped by AuthorizedGitHubActionsCiAiWorkflowDispatcher
/// before production dispatch is exposed.
/// </summary>
public sealed record GitHubAppCiAiHostAdapters(
    GitHubAppInstallationTokenProvider Credentials,
    GitHubActionsWorkflowDefinitionReader WorkflowDefinitionReader,
    GitHubActionsCiAiDispatchHostObservationProvider DispatchObservationProvider,
    GitHubActionsCiAiWorkflowDispatcher WorkflowDispatcher)
{
    public static GitHubAppCiAiHostAdapters Create(
        HttpClient pinnedGitHubApiClient,
        IGitHubAppInstallationConfiguration configuration,
        CiWorkflowObserverProfile observerProfile,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(pinnedGitHubApiClient);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(observerProfile);

        var credentials = new GitHubAppInstallationTokenProvider(
            pinnedGitHubApiClient, configuration, timeProvider);
        var workflowReader = new GitHubActionsWorkflowDefinitionReader(
            pinnedGitHubApiClient, credentials);
        var observations = new GitHubActionsCiAiDispatchHostObservationProvider(
            pinnedGitHubApiClient, credentials, workflowReader, timeProvider);
        var dispatcher = new GitHubActionsCiAiWorkflowDispatcher(
            pinnedGitHubApiClient, credentials, observerProfile);

        return new GitHubAppCiAiHostAdapters(credentials, workflowReader, observations, dispatcher);
    }
}
