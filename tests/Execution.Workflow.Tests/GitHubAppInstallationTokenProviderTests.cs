using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class GitHubAppInstallationTokenProviderTests
{
    [Fact]
    public async Task ExchangesAppJwtForOneRepositoryScopedInstallationTokenAndCachesIt()
    {
        using var appKey = RSA.Create(2048);
        var privatePem = appKey.ExportPkcs8PrivateKeyPem();
        var responseCount = 0;
        string? authorization = null;
        string? requestBody = null;
        Uri? requestUri = null;
        var expiresAt = DateTimeOffset.UtcNow.AddHours(1);

        var handler = new StubHandler(async request =>
        {
            responseCount++;
            authorization = request.Headers.Authorization?.ToString();
            requestUri = request.RequestUri;
            requestBody = await request.Content!.ReadAsStringAsync();
            return JsonResponse(HttpStatusCode.Created, $$"""
                {
                  "token": "ghs_test-installation-token",
                  "expires_at": "{{expiresAt:O}}",
                  "repositories": [
                    { "full_name": "TrentBest/TheSingularityWorkshop.FSM_Execution" }
                  ]
                }
                """);
        });
        using var client = new HttpClient(handler);
        var configuration = new StubConfiguration("12345", privatePem, "98765");
        var provider = new GitHubAppInstallationTokenProvider(client, configuration);

        var first = await provider.GetTokenAsync("TrentBest/TheSingularityWorkshop.FSM_Execution", CancellationToken.None);
        var second = await provider.GetTokenAsync("TrentBest/TheSingularityWorkshop.FSM_Execution");

        Assert.Equal("ghs_test-installation-token", first);
        Assert.Equal(first, second);
        Assert.Equal(1, responseCount);
        Assert.Equal("https://api.github.com/app/installations/98765/access_tokens", requestUri!.AbsoluteUri);
        Assert.StartsWith("Bearer ", authorization!);
        Assert.DoesNotContain("ghs_test-installation-token", authorization!, StringComparison.Ordinal);

        using var requestJson = JsonDocument.Parse(requestBody!);
        var root = requestJson.RootElement;
        Assert.Equal("TheSingularityWorkshop.FSM_Execution",
            root.GetProperty("repositories")[0].GetString());
        var permissions = root.GetProperty("permissions");
        Assert.Equal("write", permissions.GetProperty("actions").GetString());
        Assert.Equal("read", permissions.GetProperty("contents").GetString());

        var jwt = authorization!["Bearer ".Length..].Split('.');
        Assert.Equal(3, jwt.Length);
        var unsigned = jwt[0] + "." + jwt[1];
        var signature = DecodeBase64Url(jwt[2]);
        using var header = JsonDocument.Parse(DecodeBase64Url(jwt[0]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());

        using var publicKey = RSA.Create();
        publicKey.ImportSubjectPublicKeyInfo(appKey.ExportSubjectPublicKeyInfo(), out _);
        Assert.True(publicKey.VerifyData(
            Encoding.ASCII.GetBytes(unsigned), signature, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1));

        using var claims = JsonDocument.Parse(DecodeBase64Url(jwt[1]));
        Assert.Equal("12345", claims.RootElement.GetProperty("iss").GetString());
    }

    [Fact]
    public void RejectsNonRsaPrivateKeyBeforeMakingNetworkRequest()
    {
        using var ecdsaKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = new HttpClient(new StubHandler(_ =>
            Task.FromResult(JsonResponse(HttpStatusCode.Created, "{}"))));

        var exception = Assert.Throws<ArgumentException>(() =>
            new GitHubAppInstallationTokenProvider(
                client,
                new StubConfiguration("12345", ecdsaKey.ExportPkcs8PrivateKeyPem(), "98765")));

        Assert.Contains("RSA private key", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RejectsInstallationTokenWhoseGrantedRepositoryScopeIsWiderOrDifferent()
    {
        using var appKey = RSA.Create(2048);
        var handler = new StubHandler(_ => Task.FromResult(JsonResponse(HttpStatusCode.Created, $$"""
            {
              "token": "ghs_wrong-scope",
              "expires_at": "{{DateTimeOffset.UtcNow.AddHours(1):O}}",
              "repositories": [
                { "full_name": "TrentBest/AnotherRepository" }
              ]
            }
            """)));
        using var client = new HttpClient(handler);
        var provider = new GitHubAppInstallationTokenProvider(
            client, new StubConfiguration("12345", appKey.ExportPkcs8PrivateKeyPem(), "98765"));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await provider.GetTokenAsync("TrentBest/TheSingularityWorkshop.FSM_Execution"));
    }

    [Fact]
    public async Task DoesNotCacheFailedTokenExchange()
    {
        using var appKey = RSA.Create(2048);
        var calls = 0;
        var handler = new StubHandler(_ =>
        {
            calls++;
            return Task.FromResult(JsonResponse(HttpStatusCode.Forbidden, "{}"));
        });
        using var client = new HttpClient(handler);
        var provider = new GitHubAppInstallationTokenProvider(
            client, new StubConfiguration("12345", appKey.ExportPkcs8PrivateKeyPem(), "98765"));

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await provider.GetTokenAsync("TrentBest/TheSingularityWorkshop.FSM_Execution"));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ImplementsBothHostCredentialBoundariesWithTheSameRepositoryScope()
    {
        using var appKey = RSA.Create(2048);
        var calls = 0;
        var handler = new StubHandler(_ =>
        {
            calls++;
            return Task.FromResult(JsonResponse(HttpStatusCode.Created, $$"""
                {
                  "token": "ghs_scoped",
                  "expires_at": "{{DateTimeOffset.UtcNow.AddHours(1):O}}",
                  "repositories": [
                    { "full_name": "TrentBest/TheSingularityWorkshop.FSM_Execution" }
                  ]
                }
                """));
        });
        using var client = new HttpClient(handler);
        var provider = new GitHubAppInstallationTokenProvider(
            client, new StubConfiguration("12345", appKey.ExportPkcs8PrivateKeyPem(), "98765"));

        var readToken = await ((IGitHubActionsReadCredentialProvider)provider)
            .GetTokenAsync("TrentBest/TheSingularityWorkshop.FSM_Execution", CancellationToken.None);
        var dispatchToken = await ((IGitHubActionsWorkflowDispatchCredentialProvider)provider)
            .GetTokenAsync("TrentBest/TheSingularityWorkshop.FSM_Execution");

        Assert.Equal("ghs_scoped", readToken);
        Assert.Equal(readToken, dispatchToken);
        Assert.Equal(1, calls);
    }

    private static byte[] DecodeBase64Url(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized += new string('=', (4 - normalized.Length % 4) % 4);
        return Convert.FromBase64String(normalized);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json)
        => new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubConfiguration(string appId, string privateKeyPem, string installationId)
        : IGitHubAppInstallationConfiguration
    {
        public string AppId => appId;
        public string PrivateKeyPem => privateKeyPem;
        public string GetInstallationId(string repository) => installationId;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> response)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) => response(request);
    }
}
