using System.Security.Cryptography;
using System.Text.Json;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class EcdsaHostTaskActionReceiptVerifierTests
{
    [Fact]
    public void VerifiesOnlySignaturesFromConfiguredIssuerKeys()
    {
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = new EcdsaHostTaskActionReceiptVerifier(
            new Dictionary<string, string> { ["trusted-host"] = signingKey.ExportSubjectPublicKeyInfoPem() });
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        var signature = Convert.ToBase64String(signingKey.SignData(payload, HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence));

        Assert.True(verifier.IsTrustedIssuer("trusted-host"));
        Assert.False(verifier.IsTrustedIssuer("unknown-host"));
        Assert.True(verifier.VerifySignature("trusted-host", payload, signature));
        Assert.False(verifier.VerifySignature("unknown-host", payload, signature));
        Assert.False(verifier.VerifySignature("trusted-host", new byte[] { 5, 4, 3, 2, 1 }, signature));
        Assert.False(verifier.VerifySignature("trusted-host", payload, "not-base64"));
        var forged = Convert.ToBase64String(otherKey.SignData(payload, HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence));
        Assert.False(verifier.VerifySignature("trusted-host", payload, forged));
    }

    [Fact]
    public void LoadsPublicIssuerKeysFromBoundedTrustFile()
    {
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var path = Path.Combine(Path.GetTempPath(), $"execution-host-trust-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["trusted-host"] = signingKey.ExportSubjectPublicKeyInfoPem()
            }));
            using var verifier = EcdsaHostTaskActionReceiptVerifier.LoadFromFile(path);
            var payload = new byte[] { 9, 8, 7 };
            var signature = Convert.ToBase64String(signingKey.SignData(payload, HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence));
            Assert.True(verifier.VerifySignature("trusted-host", payload, signature));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void RejectsMissingAndMalformedTrustFiles()
    {
        Assert.Throws<ArgumentException>(() => EcdsaHostTaskActionReceiptVerifier.LoadFromFile(" "));
        Assert.Throws<InvalidDataException>(() =>
            EcdsaHostTaskActionReceiptVerifier.LoadFromFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".json")));
    }
}
