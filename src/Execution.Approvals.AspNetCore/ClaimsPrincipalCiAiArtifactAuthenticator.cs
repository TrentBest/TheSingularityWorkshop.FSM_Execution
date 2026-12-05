using Microsoft.AspNetCore.Http;
using TheSingularityWorkshop.Execution;

namespace TheSingularityWorkshop.Execution.Approvals;

/// <summary>
/// Adapts an already-authenticated ASP.NET Core ClaimsPrincipal to the CiAi notice and artifact
/// storage authentication contracts. The configured authentication middleware must validate
/// token signature, issuer, audience, expiry, and any provider-specific claims before this
/// adapter is invoked. This class never parses bearer tokens or accepts identity from headers.
/// </summary>
public sealed class ClaimsPrincipalCiAiArtifactAuthenticator :
    ICiAiArtifactNoticeAuthenticator,
    ICiAiArtifactStorageAuthenticator
{
    public const string DefaultIdentityClaimType = "ciai_identity";
    public const string DefaultScopeClaimType = "scope";
    public const string DefaultNoticeScope = "ciai.artifacts.notice";

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IReadOnlyDictionary<string, IReadOnlySet<string>> _scopesByIdentity;
    private readonly string _identityClaimType;
    private readonly string _scopeClaimType;
    private readonly string _noticeScope;

    public ClaimsPrincipalCiAiArtifactAuthenticator(
        IHttpContextAccessor httpContextAccessor,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> scopesByIdentity,
        string identityClaimType = DefaultIdentityClaimType,
        string scopeClaimType = DefaultScopeClaimType,
        string noticeScope = DefaultNoticeScope)
    {
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        ArgumentNullException.ThrowIfNull(scopesByIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(identityClaimType);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeClaimType);
        ArgumentException.ThrowIfNullOrWhiteSpace(noticeScope);

        var policies = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var pair in scopesByIdentity)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 128 ||
                pair.Key.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
                throw new ArgumentException("Configured CiAi identities must be bounded tokens.", nameof(scopesByIdentity));
            ArgumentNullException.ThrowIfNull(pair.Value);
            var scopes = pair.Value.ToHashSet(StringComparer.Ordinal);
            if (scopes.Count == 0 || scopes.Any(scope =>
                string.IsNullOrWhiteSpace(scope) || scope.Length > 128 ||
                scope.Any(character => char.IsControl(character) || char.IsWhiteSpace(character))))
                throw new ArgumentException("Each configured CiAi identity must have valid scope names.", nameof(scopesByIdentity));
            policies.Add(pair.Key, scopes);
        }
        if (policies.Count == 0)
            throw new ArgumentException("At least one CiAi identity policy is required.", nameof(scopesByIdentity));

        _scopesByIdentity = policies;
        _identityClaimType = identityClaimType;
        _scopeClaimType = scopeClaimType;
        _noticeScope = noticeScope;
    }

    /// <inheritdoc />
    public ValueTask<string> AuthenticateSenderAsync(CancellationToken cancellationToken) =>
        AuthenticateAsync(_noticeScope, cancellationToken);

    /// <inheritdoc />
    public ValueTask<string> AuthenticateAsync(string requiredScope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(requiredScope) || requiredScope.Length > 128 ||
            requiredScope.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new ArgumentException("A valid CiAi scope is required.", nameof(requiredScope));

        var principal = _httpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("CiAi artifact request has no authenticated principal.");

        var identity = principal.FindFirst(_identityClaimType)?.Value;
        if (string.IsNullOrWhiteSpace(identity) ||
            !_scopesByIdentity.TryGetValue(identity, out var allowedScopes) ||
            !allowedScopes.Contains(requiredScope))
            throw new UnauthorizedAccessException("Authenticated principal is not registered for the requested CiAi scope.");

        var tokenScopes = principal.FindAll(_scopeClaimType)
            .SelectMany(claim => claim.Value.Split(' ',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToHashSet(StringComparer.Ordinal);
        if (!tokenScopes.Contains(requiredScope))
            throw new UnauthorizedAccessException("Authenticated token does not carry the required CiAi scope.");

        return ValueTask.FromResult(identity);
    }
}
