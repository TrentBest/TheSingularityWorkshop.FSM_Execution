using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Authenticated, host-mapped boundary between a validated ingress JWT and the
/// durable notice ledger. The HTTP host remains responsible for TLS, bearer
/// extraction, request mapping lookup, rate limiting, and response serialization.
/// </summary>
public sealed class CiAiArtifactNoticeIngressService
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly CiAiArtifactIngressTokenValidator _tokenValidator;
    private readonly JsonlCiAiArtifactNoticeReceiptLedger _receiptLedger;
    private readonly string _expectedProviderRepository;

    public CiAiArtifactNoticeIngressService(
        CiAiArtifactIngressTokenValidator tokenValidator,
        JsonlCiAiArtifactNoticeReceiptLedger receiptLedger,
        string expectedProviderRepository)
    {
        ArgumentNullException.ThrowIfNull(tokenValidator);
        ArgumentNullException.ThrowIfNull(receiptLedger);
        if (!IsCanonicalRepository(expectedProviderRepository))
            throw new ArgumentException("A canonical registered CiAi provider repository is required.", nameof(expectedProviderRepository));

        _tokenValidator = tokenValidator;
        _receiptLedger = receiptLedger;
        _expectedProviderRepository = expectedProviderRepository;
    }

    /// <summary>
    /// Validates the bearer credential against the host's persisted request mapping,
    /// parses the canonical CiAi v1 notice, binds both recipient identities, and
    /// durably accepts the exact request bytes. No artifact retrieval is performed.
    /// </summary>
    public (CiAiArtifactNoticeReceiptOutcome Outcome, CiAiArtifactNoticeReceipt Receipt) Accept(
        string bearerToken,
        string expectedTargetRepository,
        ReadOnlySpan<byte> exactRequestBody,
        DateTimeOffset now)
    {
        var claims = _tokenValidator.Validate(bearerToken, expectedTargetRepository, now);
        if (!string.Equals(claims.TargetRepository, expectedTargetRepository, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("The ingress token target does not match the host request mapping.");

        if (exactRequestBody.IsEmpty || exactRequestBody.Length > 64 * 1024)
            throw new ArgumentException("The exact notice body must be non-empty and no larger than 64 KiB.", nameof(exactRequestBody));

        string json;
        try
        {
            json = StrictUtf8.GetString(exactRequestBody);
        }
        catch (DecoderFallbackException exception)
        {
            throw new ArgumentException("The exact notice body must be valid UTF-8.", nameof(exactRequestBody), exception);
        }

        ArtifactReadyNotice notice;
        try
        {
            using var document = JsonDocument.Parse(json);
            RejectDuplicateProperties(document.RootElement);
            notice = JsonSerializer.Deserialize<ArtifactReadyNotice>(json, JsonOptions)
                ?? throw new ArgumentException("The artifact-ready notice cannot be null.", nameof(exactRequestBody));
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The artifact-ready notice must be valid CiAi v1 JSON.", nameof(exactRequestBody), exception);
        }

        if (notice.ContractVersion != ArtifactReadyNotice.SupportedContractVersion ||
            !string.Equals(notice.RecipientIdentity, claims.ReceiverIdentity, StringComparison.Ordinal) ||
            !string.Equals(notice.Manifest.ClientIdentity, claims.ReceiverIdentity, StringComparison.Ordinal) ||
            !string.Equals(notice.Manifest.ProviderRepository, _expectedProviderRepository, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("The artifact-ready notice recipient or provider does not match host registration.");

        if (notice.NotifiedAt > now || notice.NotifiedAt < notice.Manifest.CreatedAt ||
            now >= notice.Manifest.ExpiresAt)
            throw new ArgumentException("The artifact-ready notice is outside its permitted availability window.", nameof(exactRequestBody));

        var normalized = CiAiArtifactReadyNotice.FromUtf8Bytes(
            claims.SenderIdentity,
            notice.NoticeId,
            notice.Manifest.IdempotencyKey,
            exactRequestBody);
        return _receiptLedger.Accept(normalized, now);
    }

    private static bool IsCanonicalRepository(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 200)
            return false;
        var parts = value.Split('/');
        return parts.Length == 2 && parts.All(part =>
            part.Length is > 0 and <= 100 && part is not "." and not ".." &&
            part.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'));
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                        throw new ArgumentException("The artifact-ready notice must not contain duplicate JSON property names.");
                    RejectDuplicateProperties(property.Value);
                }
                break;
            }
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    RejectDuplicateProperties(item);
                break;
        }
    }
}
