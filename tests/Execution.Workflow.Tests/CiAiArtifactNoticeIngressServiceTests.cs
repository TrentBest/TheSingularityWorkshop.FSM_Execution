using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CiAiArtifactNoticeIngressServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);
    private const string Issuer = "https://identity.example.test";
    private const string Sender = "ciai-production";
    private const string Receiver = "execution-production";
    private const string TargetRepository = "TrentBest/Example";
    private const string ProviderRepository = "TrentBest/TheSingularityWorkshop.CiAi";

    [Fact]
    public void AcceptsCanonicalNoticeAndReturnsOriginalReceiptForExactRetry()
    {
        using var rsa = RSA.Create(2048);
        using var validator = CreateValidator(rsa);
        var path = NewLedgerPath();
        try
        {
            var ledger = new JsonlCiAiArtifactNoticeReceiptLedger(path);
            var service = new CiAiArtifactNoticeIngressService(validator, ledger, ProviderRepository);
            var body = NoticeJson();
            var token = Token(rsa);

            var first = service.Accept(token, TargetRepository, Encoding.UTF8.GetBytes(body), Now);
            var retry = new CiAiArtifactNoticeIngressService(validator,
                new JsonlCiAiArtifactNoticeReceiptLedger(path), ProviderRepository)
                .Accept(token, TargetRepository, Encoding.UTF8.GetBytes(body), Now.AddSeconds(1));

            Assert.Equal(CiAiArtifactNoticeReceiptOutcome.Accepted, first.Outcome);
            Assert.Equal(CiAiArtifactNoticeReceiptOutcome.Duplicate, retry.Outcome);
            Assert.Equal(first.Receipt, retry.Receipt);
            Assert.Equal(body, first.Receipt.PayloadUtf8);
        }
        finally { DeleteLedger(path); }
    }

    [Fact]
    public void RejectsRecipientAndProviderMismatchesBeforeReceipt()
    {
        using var rsa = RSA.Create(2048);
        using var validator = CreateValidator(rsa);
        var path = NewLedgerPath();
        try
        {
            var service = new CiAiArtifactNoticeIngressService(validator,
                new JsonlCiAiArtifactNoticeReceiptLedger(path), ProviderRepository);
            Assert.Throws<UnauthorizedAccessException>(() =>
                service.Accept(Token(rsa), TargetRepository,
                    Encoding.UTF8.GetBytes(NoticeJson(recipient: "other-client")), Now));
            Assert.Throws<UnauthorizedAccessException>(() =>
                service.Accept(Token(rsa), TargetRepository,
                    Encoding.UTF8.GetBytes(NoticeJson(provider: "Other/Provider")), Now));
            Assert.Empty(new JsonlCiAiArtifactNoticeReceiptLedger(path).GetAll());
        }
        finally { DeleteLedger(path); }
    }

    [Fact]
    public void RejectsDuplicatePropertiesMalformedUtf8OversizeAndExpiredNotice()
    {
        using var rsa = RSA.Create(2048);
        using var validator = CreateValidator(rsa);
        var path = NewLedgerPath();
        try
        {
            var service = new CiAiArtifactNoticeIngressService(validator,
                new JsonlCiAiArtifactNoticeReceiptLedger(path), ProviderRepository);
            var duplicate = NoticeJson().Replace("\"noticeId\":\"notice-1\",",
                "\"noticeId\":\"notice-1\",\"NoticeId\":\"notice-1\",", StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() =>
                service.Accept(Token(rsa), TargetRepository, Encoding.UTF8.GetBytes(duplicate), Now));
            Assert.Throws<ArgumentException>(() =>
                service.Accept(Token(rsa), TargetRepository, new byte[] { 0xC3, 0x28 }, Now));
            Assert.Throws<ArgumentException>(() =>
                service.Accept(Token(rsa), TargetRepository, new byte[64 * 1024 + 1], Now));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                service.Accept(Token(rsa), TargetRepository,
                    Encoding.UTF8.GetBytes(NoticeJson(expiresAt: Now)), Now));
            Assert.Empty(new JsonlCiAiArtifactNoticeReceiptLedger(path).GetAll());
        }
        finally { DeleteLedger(path); }
    }

    private static CiAiArtifactIngressTokenValidator CreateValidator(RSA rsa) =>
        new(Issuer, Sender, Receiver, new[] { TargetRepository },
            new Dictionary<string, string> { ["key-1"] = rsa.ExportSubjectPublicKeyInfoPem() });

    private static string Token(RSA rsa)
    {
        var claims = new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["sub"] = Sender,
            ["aud"] = CiAiArtifactIngressTokenValidator.RequiredAudience,
            ["scope"] = CiAiArtifactIngressTokenValidator.RequiredScope,
            ["repositories"] = new[] { TargetRepository },
            ["iat"] = Now.ToUnixTimeSeconds(),
            ["nbf"] = Now.ToUnixTimeSeconds(),
            ["exp"] = Now.AddMinutes(5).ToUnixTimeSeconds(),
            ["jti"] = "ingress-test-token"
        };
        var header = JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT", kid = "key-1" });
        var payload = JsonSerializer.SerializeToUtf8Bytes(claims);
        var input = Base64Url(header) + "." + Base64Url(payload);
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return input + "." + Base64Url(signature);
    }

    private static string NoticeJson(
        string recipient = Receiver,
        string provider = ProviderRepository,
        DateTimeOffset? expiresAt = null)
    {
        var manifest = new
        {
            requestId = "request-1",
            operationId = "operation-1",
            idempotencyKey = "artifact-request-1",
            providerRepository = provider,
            capabilityId = "workflow-evidence",
            capabilityVersion = "1.0.0",
            implementationRevision = "development",
            artifactId = "workflow-evidence-packet",
            artifactVersion = "1",
            sourceSha = new string('a', 40),
            digestAlgorithm = "SHA-256",
            digest = new string('b', 64),
            mediaType = "application/json",
            sizeBytes = 128,
            retrievalUri = new Uri("https://artifacts.example.test/evidence/1"),
            createdAt = Now.AddMinutes(-1),
            expiresAt = expiresAt ?? Now.AddMinutes(10),
            retentionClass = "standard",
            clientIdentity = recipient,
            providerRunId = 42
        };
        return JsonSerializer.Serialize(new
        {
            contractVersion = 1,
            noticeId = "notice-1",
            recipientIdentity = recipient,
            manifest,
            notifiedAt = Now
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string NewLedgerPath() =>
        Path.Combine(Path.GetTempPath(), $"execution-ciai-ingress-{Guid.NewGuid():N}.jsonl");

    private static void DeleteLedger(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
