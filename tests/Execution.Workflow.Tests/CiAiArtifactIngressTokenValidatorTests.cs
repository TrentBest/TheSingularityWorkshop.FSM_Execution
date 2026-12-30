using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CiAiArtifactIngressTokenValidatorTests
{
    private const string Issuer = "https://identity.example.test";
    private const string Sender = "ciai-production";
    private const string Receiver = "execution-production";
    private const string Repository = "TrentBest/Example";
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AcceptsValidHostIssuedTokenAndReturnsBoundSenderAndReceiver()
    {
        using var rsa = RSA.Create(2048);
        var pem = rsa.ExportSubjectPublicKeyInfoPem();
        using var validator = CreateValidator(pem);
        var token = CreateToken(rsa, Now, new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["sub"] = Sender,
            ["aud"] = CiAiArtifactIngressTokenValidator.RequiredAudience,
            ["scope"] = "openid execution.ci-evidence.deliver",
            ["repositories"] = new[] { Repository },
            ["iat"] = Now.ToUnixTimeSeconds(),
            ["nbf"] = Now.ToUnixTimeSeconds(),
            ["exp"] = Now.AddMinutes(5).ToUnixTimeSeconds(),
            ["jti"] = "unique-token-1"
        });

        var claims = validator.Validate(token, Repository, Now);

        Assert.Equal(Issuer, claims.Issuer);
        Assert.Equal(Sender, claims.SenderIdentity);
        Assert.Equal(Receiver, claims.ReceiverIdentity);
        Assert.Equal("unique-token-1", claims.TokenId);
        Assert.Equal(Repository, claims.TargetRepository);
        Assert.Equal(Now.AddMinutes(5), claims.ExpiresAt);
    }

    [Fact]
    public void RejectsSignatureTamperingAndUnregisteredKeyId()
    {
        using var rsa = RSA.Create(2048);
        using var other = RSA.Create(2048);
        using var validator = CreateValidator(rsa.ExportSubjectPublicKeyInfoPem());
        var valid = CreateToken(rsa, Now, Claims());
        var tokenParts = valid.Split('.');
        tokenParts[2] = (tokenParts[2][0] == 'A' ? "B" : "A") + tokenParts[2][1..];
        var tampered = string.Join('.', tokenParts);
        var unknownKey = CreateToken(rsa, Now, Claims(), "unknown-key");

        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(tampered, Repository, Now));
        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(unknownKey, Repository, Now));
        var otherSignature = CreateToken(other, Now, Claims());
        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(otherSignature, Repository, Now));
    }

    [Theory]
    [InlineData("iss", "https://untrusted.example.test")]
    [InlineData("sub", "other-sender")]
    [InlineData("aud", "other-audience")]
    [InlineData("scope", "execution.read")]
    public void RejectsWrongIssuerSenderAudienceOrScope(string claim, string value)
    {
        using var rsa = RSA.Create(2048);
        using var validator = CreateValidator(rsa.ExportSubjectPublicKeyInfoPem());
        var claims = Claims();
        claims[claim] = value;
        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(CreateToken(rsa, Now, claims), Repository, Now));
    }

    [Fact]
    public void RequiresBothTokenAndHostRepositoryAllowlist()
    {
        using var rsa = RSA.Create(2048);
        using var validator = CreateValidator(rsa.ExportSubjectPublicKeyInfoPem());
        var claims = Claims();
        claims["repositories"] = new[] { "Other/Repository" };

        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(CreateToken(rsa, Now, claims), Repository, Now));
        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(CreateToken(rsa, Now, Claims()), "Other/Repository", Now));
    }

    [Theory]
    [InlineData(1, 1, 300)]
    [InlineData(0, 301, 600)]
    [InlineData(0, 0, 301)]
    [InlineData(0, 0, 0)]
    public void RejectsNotYetValidExpiredOrOverlongTokens(long issuedOffset, long notBeforeOffset, long expiresOffset)
    {
        using var rsa = RSA.Create(2048);
        using var validator = CreateValidator(rsa.ExportSubjectPublicKeyInfoPem());
        var claims = Claims();
        claims["iat"] = Now.AddSeconds(issuedOffset).ToUnixTimeSeconds();
        claims["nbf"] = Now.AddSeconds(notBeforeOffset).ToUnixTimeSeconds();
        claims["exp"] = Now.AddSeconds(expiresOffset).ToUnixTimeSeconds();

        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(CreateToken(rsa, Now, claims), Repository, Now));
    }

    [Fact]
    public void RejectsMalformedRepositoryClaimsAndMalformedCompactTokens()
    {
        using var rsa = RSA.Create(2048);
        using var validator = CreateValidator(rsa.ExportSubjectPublicKeyInfoPem());
        var claims = Claims();
        claims["repositories"] = "TrentBest/Example";

        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate(CreateToken(rsa, Now, claims), Repository, Now));
        Assert.Throws<UnauthorizedAccessException>(() => validator.Validate("not.a.jwt.extra", Repository, Now));
    }

    [Fact]
    public void RejectsWeakOrMissingTrustConfiguration()
    {
        using var rsa = RSA.Create(1024);
        Assert.Throws<ArgumentException>(() => CreateValidator(rsa.ExportSubjectPublicKeyInfoPem()));
        using var strong = RSA.Create(2048);
        Assert.Throws<ArgumentException>(() => new CiAiArtifactIngressTokenValidator(
            Issuer, Sender, Receiver, Array.Empty<string>(),
            new Dictionary<string, string> { ["key-1"] = strong.ExportSubjectPublicKeyInfoPem() }));
    }

    private static CiAiArtifactIngressTokenValidator CreateValidator(string publicKey) =>
        new(Issuer, Sender, Receiver, new[] { Repository },
            new Dictionary<string, string> { ["key-1"] = publicKey });

    private static Dictionary<string, object> Claims() => new()
    {
        ["iss"] = Issuer, ["sub"] = Sender,
        ["aud"] = CiAiArtifactIngressTokenValidator.RequiredAudience,
        ["scope"] = CiAiArtifactIngressTokenValidator.RequiredScope,
        ["repositories"] = new[] { Repository },
        ["iat"] = Now.ToUnixTimeSeconds(),
        ["nbf"] = Now.ToUnixTimeSeconds(),
        ["exp"] = Now.AddMinutes(5).ToUnixTimeSeconds(),
        ["jti"] = "unique-token-1"
    };

    private static string CreateToken(
        RSA signer,
        DateTimeOffset now,
        Dictionary<string, object> claims,
        string keyId = "key-1")
    {
        var header = JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT", kid = keyId });
        var payload = JsonSerializer.SerializeToUtf8Bytes(claims);
        var signingInput = Base64Url(header) + "." + Base64Url(payload);
        var signature = signer.SignData(Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + Base64Url(signature);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
