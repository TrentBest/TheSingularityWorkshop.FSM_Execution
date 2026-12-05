using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.Execution.Approvals;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class ClaimsPrincipalCiAiArtifactAuthenticatorTests
{
    [Fact]
    public async Task AuthenticatesRegisteredIdentityOnlyForTokenAndHostApprovedScopes()
    {
        var context = new DefaultHttpContext();
        context.User = Principal(
            ("ciai_identity", "ciai-production"),
            ("scope", "ciai.artifacts.notice ciai.artifacts.write"));
        var authenticator = Create(context,
            new Dictionary<string, IReadOnlyCollection<string>>
            {
                ["ciai-production"] = new[] { "ciai.artifacts.notice", "ciai.artifacts.write" },
                ["foundry-production"] = new[] { "ciai.artifacts.read" }
            });

        Assert.Equal("ciai-production",
            await authenticator.AuthenticateSenderAsync(CancellationToken.None));
        Assert.Equal("ciai-production",
            await authenticator.AuthenticateAsync(CiAiArtifactStorageCoordinator.UploadScope, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authenticator.AuthenticateAsync(CiAiArtifactStorageCoordinator.DownloadScope, CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task RejectsUnauthenticatedPrincipal()
    {
        var context = new DefaultHttpContext();
        context.User = Principal(("ciai_identity", "ciai-production"),
            ("scope", "ciai.artifacts.write"), authenticated: false);
        var authenticator = Create(context,
            new Dictionary<string, IReadOnlyCollection<string>>
            {
                ["ciai-production"] = new[] { "ciai.artifacts.write" }
            });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authenticator.AuthenticateAsync(CiAiArtifactStorageCoordinator.UploadScope, CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task RejectsTokenMissingRequiredScopeEvenWhenHostPolicyAllowsIt()
    {
        var context = new DefaultHttpContext();
        context.User = Principal(("ciai_identity", "ciai-production"),
            ("scope", "ciai.artifacts.notice"));
        var authenticator = Create(context,
            new Dictionary<string, IReadOnlyCollection<string>>
            {
                ["ciai-production"] = new[] { "ciai.artifacts.notice", "ciai.artifacts.write" }
            });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authenticator.AuthenticateAsync(CiAiArtifactStorageCoordinator.UploadScope, CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task RejectsIdentityThatIsNotInHostRegistration()
    {
        var context = new DefaultHttpContext();
        context.User = Principal(("ciai_identity", "unregistered"),
            ("scope", "ciai.artifacts.write"));
        var authenticator = Create(context,
            new Dictionary<string, IReadOnlyCollection<string>>
            {
                ["ciai-production"] = new[] { "ciai.artifacts.write" }
            });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authenticator.AuthenticateAsync(CiAiArtifactStorageCoordinator.UploadScope, CancellationToken.None).AsTask());
    }

    private static ClaimsPrincipalCiAiArtifactAuthenticator Create(
        HttpContext context,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> policies) =>
        new(new HttpContextAccessor { HttpContext = context }, policies);

    private static ClaimsPrincipal Principal(
        (string Type, string Value) identity,
        (string Type, string Value) scope,
        bool authenticated = true) =>
        new(new ClaimsIdentity(
            new[] { new Claim(identity.Type, identity.Value), new Claim(scope.Type, scope.Value) },
            authenticated ? "test-authentication" : null));
}
