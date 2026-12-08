using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Host-owned configuration for one GitHub App installation. The private key is supplied by
/// the host's secret store/environment and is never returned by this provider or written to disk.
/// Implementations may resolve different installation IDs for different repositories.
/// </summary>
public interface IGitHubAppInstallationConfiguration
{
    string AppId { get; }
    string PrivateKeyPem { get; }
    string GetInstallationId(string repository);
}

/// <summary>
/// Environment-backed single-installation configuration. Set GITHUB_APP_ID,
/// GITHUB_APP_PRIVATE_KEY, and GITHUB_APP_INSTALLATION_ID in the trusted host environment.
/// The installation token itself is requested with a one-repository allowlist.
/// </summary>
public sealed class EnvironmentGitHubAppInstallationConfiguration : IGitHubAppInstallationConfiguration
{
    private readonly string _appId;
    private readonly string _privateKeyPem;
    private readonly string _installationId;

    public EnvironmentGitHubAppInstallationConfiguration()
    {
        _appId = RequiredEnvironmentValue("GITHUB_APP_ID");
        _privateKeyPem = RequiredEnvironmentValue("GITHUB_APP_PRIVATE_KEY").Replace("\\n", "\n", StringComparison.Ordinal);
        _installationId = RequiredEnvironmentValue("GITHUB_APP_INSTALLATION_ID");
        if (!long.TryParse(_appId, NumberStyles.None, CultureInfo.InvariantCulture, out var appId) || appId <= 0)
            throw new InvalidOperationException("GITHUB_APP_ID must be a positive integer.");
        if (!long.TryParse(_installationId, NumberStyles.None, CultureInfo.InvariantCulture, out var installationId) || installationId <= 0)
            throw new InvalidOperationException("GITHUB_APP_INSTALLATION_ID must be a positive integer.");
    }

    public string AppId => _appId;
    public string PrivateKeyPem => _privateKeyPem;

    public string GetInstallationId(string repository)
    {
        if (!IsCanonicalRepository(repository))
            throw new ArgumentException("Repository must use canonical owner/repository identity.", nameof(repository));
        return _installationId;
    }

    private static bool IsCanonicalRepository(string? repository)
    {
        if (string.IsNullOrWhiteSpace(repository) || repository.Length > 201)
            return false;
        var parts = repository.Split('/');
        return parts.Length == 2 && parts.All(part =>
            part.Length is > 0 and <= 100 &&
            part is not "." and not ".." &&
            part.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'));
    }

    private static string RequiredEnvironmentValue(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Required GitHub App host setting '{name}' is not configured.");
        return value;
    }
}

/// <summary>
/// Exchanges a short-lived GitHub App JWT for a repository-scoped installation token.
/// Implements both the dispatch write credential and read-only Actions observer credential
/// contracts so the host can use one secret boundary for dispatch, run observation, and workflow reads.
/// The supplied HttpClient must disable automatic redirects and proxies.
/// </summary>
public sealed class GitHubAppInstallationTokenProvider :
    IGitHubActionsWorkflowDispatchCredentialProvider,
    IGitHubActionsReadCredentialProvider
{
    private readonly HttpClient _httpClient;
    private readonly IGitHubAppInstallationConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, TokenEntry> _tokens = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public GitHubAppInstallationTokenProvider(
        HttpClient httpClient,
        IGitHubAppInstallationConfiguration configuration,
        TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _timeProvider = timeProvider ?? TimeProvider.System;
        if (!long.TryParse(_configuration.AppId, NumberStyles.None, CultureInfo.InvariantCulture, out var appId) || appId <= 0)
            throw new ArgumentException("GitHub App ID must be a positive integer.", nameof(configuration));
        if (string.IsNullOrWhiteSpace(_configuration.PrivateKeyPem) ||
            !_configuration.PrivateKeyPem.Contains("BEGIN", StringComparison.Ordinal))
            throw new ArgumentException("GitHub App private key PEM is missing or malformed.", nameof(configuration));

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(_configuration.PrivateKeyPem);
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            throw new ArgumentException(
                "GitHub App private key must be a supported RSA private key PEM for RS256 authentication.",
                nameof(configuration),
                exception);
        }
    }

    public ValueTask<string?> GetTokenAsync(string repository, CancellationToken cancellationToken = default)
        => GetInstallationTokenAsync(repository, cancellationToken);

    public async ValueTask<string?> GetInstallationTokenAsync(
        string targetRepository, CancellationToken cancellationToken = default)
    {
        if (!IsCanonicalRepository(targetRepository))
            throw new ArgumentException("Repository must use canonical owner/repository identity.", nameof(targetRepository));

        var now = _timeProvider.GetUtcNow();
        if (_tokens.TryGetValue(targetRepository, out var cached) && cached.ExpiresAtUtc > now.AddMinutes(1))
            return cached.Token;

        var gate = _locks.GetOrAdd(targetRepository, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = _timeProvider.GetUtcNow();
            if (_tokens.TryGetValue(targetRepository, out cached) && cached.ExpiresAtUtc > now.AddMinutes(1))
                return cached.Token;

            var installationId = _configuration.GetInstallationId(targetRepository);
            if (!long.TryParse(installationId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedInstallationId) ||
                parsedInstallationId <= 0)
                throw new InvalidOperationException("GitHub App installation resolver returned an invalid installation ID.");

            var jwt = CreateAppJwt(_configuration.AppId, _configuration.PrivateKeyPem, now);
            var endpoint = new Uri($"https://api.github.com/app/installations/{parsedInstallationId}/access_tokens");
            var name = SplitRepositoryName(targetRepository);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                repositories = new[] { name },
                permissions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["actions"] = "write",
                    ["contents"] = "read"
                }
            });

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.UserAgent.ParseAdd("TheSingularityWorkshop-Execution/1.0");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            request.Content = new ByteArrayContent(payload);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

            using var response = await _httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.Created)
                throw new HttpRequestException(
                    $"GitHub App installation token exchange failed with HTTP {(int)response.StatusCode}.");

            if (response.Content.Headers.ContentLength is long contentLength &&
                contentLength is <= 0 or > 32 * 1024)
                throw new InvalidDataException("GitHub App token response is empty or exceeds the size limit.");

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            while (true)
            {
                var read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > 32 * 1024)
                    throw new InvalidDataException("GitHub App token response exceeds the size limit.");
                buffer.Write(chunk, 0, read);
            }

            using var document = JsonDocument.Parse(buffer.ToArray());
            var root = document.RootElement;
            if (!root.TryGetProperty("token", out var tokenElement) ||
                tokenElement.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("GitHub App token response omitted its installation token.");
            var token = tokenElement.GetString();
            if (string.IsNullOrWhiteSpace(token) || token.Length > 8192 ||
                token.Any(char.IsControl) || token.Any(char.IsWhiteSpace))
                throw new InvalidDataException("GitHub App token response contained an invalid installation token.");

            if (!root.TryGetProperty("expires_at", out var expiryElement) ||
                expiryElement.ValueKind != JsonValueKind.String ||
                !DateTimeOffset.TryParse(expiryElement.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var expiresAt) ||
                expiresAt <= _timeProvider.GetUtcNow().AddMinutes(1))
                throw new InvalidDataException("GitHub App token response omitted a valid future expiry.");

            // GitHub's installation-token endpoint may return the granted repository set.
            // If present, require the exact requested repository and reject wider scope.
            if (root.TryGetProperty("repositories", out var repositoriesElement))
            {
                if (repositoriesElement.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("GitHub App token repository scope is malformed.");
                var granted = repositoriesElement.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.Object &&
                        item.TryGetProperty("full_name", out var fullName) && fullName.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetProperty("full_name").GetString())
                    .Where(value => value is not null)
                    .ToArray();
                if (granted.Length != 1 ||
                    !string.Equals(granted[0], targetRepository, StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException("GitHub App returned a token with a repository scope different from the requested repository.");
            }

            _tokens[targetRepository] = new TokenEntry(token, expiresAt);
            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    private static string CreateAppJwt(string appId, string privateKeyPem, DateTimeOffset now)
    {
        var issuedAt = now.ToUnixTimeSeconds() - 60;
        var expiresAt = now.ToUnixTimeSeconds() + 540;
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { iat = issuedAt, exp = expiresAt, iss = appId }));
        var unsigned = header + "." + payload;

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var signature = rsa.SignData(
            Encoding.ASCII.GetBytes(unsigned),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        return unsigned + "." + Base64Url(signature);
    }

    private static string Base64Url(ReadOnlySpan<byte> bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool IsCanonicalRepository(string? repository)
    {
        if (string.IsNullOrWhiteSpace(repository) || repository.Length > 201)
            return false;
        var parts = repository.Split('/');
        return parts.Length == 2 && parts.All(part =>
            part.Length is > 0 and <= 100 &&
            part is not "." and not ".." &&
            part.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'));
    }

    private static string SplitRepositoryName(string repository) => repository.Split('/')[1];

    private sealed record TokenEntry(string Token, DateTimeOffset ExpiresAtUtc);
}
