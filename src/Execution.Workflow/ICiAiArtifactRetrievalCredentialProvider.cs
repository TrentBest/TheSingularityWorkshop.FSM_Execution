namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Host-managed bearer credential for retrieving CiAi artifacts as the registered receiver.
/// Implementations obtain short-lived credentials from identity or secret storage and must
/// never log or expose the token.
/// </summary>
public interface ICiAiArtifactRetrievalCredentialProvider
{
    ValueTask<string> GetBearerTokenAsync(CancellationToken cancellationToken = default);
}
