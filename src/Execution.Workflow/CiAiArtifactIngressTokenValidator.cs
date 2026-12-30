using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Validates host-issued RS256 JWTs for the CiAi artifact-ready ingress boundary.
/// The host supplies issuer-pinned public keys and sender/repository registrations;
/// this class performs no network key discovery and never handles signing secrets.
/// </summary>
public sealed class CiAiArtifactIngressTokenValidator : IDisposable
{
    public const string RequiredAudience = "execution-ci-evidence-ingress";
    public const string RequiredScope = "execution.ci-evidence.deliver";
    public static readonly TimeSpan MaximumTokenLifetime = TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private readonly string _issuer;
    private readonly string _senderIdentity;
    private readonly string _receiverIdentity;
    private readonly HashSet<string> _allowedRepositories;
    private readonly Dictionary<string, RSA> _keysById = new(StringComparer.Ordinal);
    private bool _disposed;

    public CiAiArtifactIngressTokenValidator(
        string issuer,
        string senderIdentity,
        string receiverIdentity,
        IEnumerable<string> allowedRepositories,
        IReadOnlyDictionary<string, string> rsaPublicKeysById)
    {
        _issuer = ValidateIdentity(issuer, nameof(issuer), 256);
        _senderIdentity = ValidateIdentity(senderIdentity, nameof(senderIdentity), 128);
        _receiverIdentity = ValidateIdentity(receiverIdentity, nameof(receiverIdentity), 128);
        ArgumentNullException.ThrowIfNull(allowedRepositories);
        ArgumentNullException.ThrowIfNull(rsaPublicKeysById);

        _allowedRepositories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var repository in allowedRepositories)
        {
            ValidateRepository(repository);
            if (!_allowedRepositories.Add(repository))
                throw new ArgumentException("Configured repository registrations must be unique.", nameof(allowedRepositories));
        }
        if (_allowedRepositories.Count is < 1 or > 128)
            throw new ArgumentException("Between one and 128 repositories must be registered.", nameof(allowedRepositories));
        if (rsaPublicKeysById.Count is < 1 or > 32)
            throw new ArgumentException("Between one and 32 issuer-pinned RSA public keys must be configured.", nameof(rsaPublicKeysById));

        try
        {
            foreach (var (keyId, pem) in rsaPublicKeysById)
            {
                ValidateIdentity(keyId, nameof(rsaPublicKeysById), 128);
                if (string.IsNullOrWhiteSpace(pem) || pem.Length > 16384)
                    throw new ArgumentException("RSA public-key PEM values must be bounded and non-empty.", nameof(rsaPublicKeysById));
                if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal) ||
                    (!pem.Contains("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) &&
                    !pem.Contains("-----BEGIN RSA PUBLIC KEY-----", StringComparison.Ordinal)))
                    throw new ArgumentException("Ingress JWT trust configuration must contain public-key PEM only.", nameof(rsaPublicKeysById));
                var key = RSA.Create();
                try
                {
                    key.ImportFromPem(pem);
                    if (key.KeySize < 2048)
                        throw new ArgumentException("Ingress JWT RSA keys must be at least 2048 bits.", nameof(rsaPublicKeysById));
                    _keysById.Add(keyId, key);
                }
                catch
                {
                    key.Dispose();
                    throw;
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Validates a bearer token for one registered target repository. The notice body
    /// must separately be checked against the returned sender and receiver identities.
    /// </summary>
    public CiAiArtifactIngressTokenClaims Validate(
        string compactJwt,
        string targetRepository,
        DateTimeOffset now)
    {
        ValidateRepository(targetRepository);
        if (string.IsNullOrWhiteSpace(compactJwt) || compactJwt.Length > 16384 || now == default)
            throw new ArgumentException("A bounded bearer token and current validation time are required.", nameof(compactJwt));

        var segments = compactJwt.Split('.');
        if (segments.Length != 3 || segments.Any(string.IsNullOrEmpty))
            throw new UnauthorizedAccessException("The CiAi ingress bearer token is malformed.");

        JsonDocument header;
        JsonDocument payload;
        byte[] signature;
        byte[] signingInput;
        try
        {
            header = JsonDocument.Parse(DecodeBase64Url(segments[0]));
            payload = JsonDocument.Parse(DecodeBase64Url(segments[1]));
            signature = DecodeBase64Url(segments[2]);
            signingInput = Encoding.ASCII.GetBytes(segments[0] + "." + segments[1]);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            throw new UnauthorizedAccessException("The CiAi ingress bearer token is malformed.", exception);
        }

        using (header)
        using (payload)
        {
            var headerRoot = header.RootElement;
            RejectDuplicateProperties(headerRoot);
            var root = payload.RootElement;
            RejectDuplicateProperties(root);
            if (headerRoot.ValueKind != JsonValueKind.Object ||
                !headerRoot.TryGetProperty("alg", out var algorithm) ||
                algorithm.ValueKind != JsonValueKind.String ||
                algorithm.GetString() != "RS256" ||
                !headerRoot.TryGetProperty("kid", out var keyIdElement) ||
                keyIdElement.ValueKind != JsonValueKind.String)
                throw new UnauthorizedAccessException("The CiAi ingress token must use a registered RS256 signing key.");
            var keyId = keyIdElement.GetString();
            if (string.IsNullOrWhiteSpace(keyId))
                throw new UnauthorizedAccessException("The CiAi ingress token signing-key identifier is missing.");

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (!_keysById.TryGetValue(keyId, out var key))
                    throw new UnauthorizedAccessException("The CiAi ingress token signing key is not registered.");
                try
                {
                    if (!key.VerifyData(signingInput, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                        throw new UnauthorizedAccessException("The CiAi ingress token signature is invalid or untrusted.");
                }
                catch (CryptographicException exception)
                {
                    throw new UnauthorizedAccessException("The CiAi ingress token signature is malformed.", exception);
                }
            }

            if (root.ValueKind != JsonValueKind.Object)
                throw new UnauthorizedAccessException("The CiAi ingress token claims must be a JSON object.");

            var issuer = RequiredString(root, "iss");
            var subject = RequiredString(root, "sub");
            var audience = RequiredString(root, "aud");
            var scope = RequiredString(root, "scope");
            var tokenId = RequiredString(root, "jti");
            var issuedAt = RequiredUnixTime(root, "iat");
            var notBefore = RequiredUnixTime(root, "nbf");
            var expiresAt = RequiredUnixTime(root, "exp");

            if (!string.Equals(issuer, _issuer, StringComparison.Ordinal) ||
                !string.Equals(subject, _senderIdentity, StringComparison.Ordinal) ||
                !string.Equals(audience, RequiredAudience, StringComparison.Ordinal) ||
                !scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(RequiredScope, StringComparer.Ordinal))
                throw new UnauthorizedAccessException("The CiAi ingress token issuer, sender, audience, or scope is not authorized.");

            if (issuedAt > now || notBefore > now || expiresAt <= now ||
                expiresAt <= issuedAt || expiresAt - issuedAt > MaximumTokenLifetime ||
                notBefore > expiresAt || issuedAt > notBefore)
                throw new UnauthorizedAccessException("The CiAi ingress token is outside its permitted five-minute validity window.");

            if (!root.TryGetProperty("repositories", out var repositories) ||
                repositories.ValueKind != JsonValueKind.Array)
                throw new UnauthorizedAccessException("The CiAi ingress token must contain an explicit repository allowlist.");

            var tokenRepositories = new HashSet<string>(StringComparer.Ordinal);
            foreach (var repository in repositories.EnumerateArray())
            {
                if (repository.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(repository.GetString()) ||
                    !tokenRepositories.Add(repository.GetString()!))
                    throw new UnauthorizedAccessException("The CiAi ingress token repository allowlist is malformed.");
            }

            if (tokenRepositories.Count == 0 ||
                tokenRepositories.Any(repository => !_allowedRepositories.Contains(repository)) ||
                !tokenRepositories.Contains(targetRepository) || !_allowedRepositories.Contains(targetRepository))
                throw new UnauthorizedAccessException("The CiAi sender is not authorized for the target repository allowlist.");

            return new CiAiArtifactIngressTokenClaims(
                issuer, subject, _receiverIdentity, tokenId, targetRepository, issuedAt, notBefore, expiresAt);
        }
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                        throw new UnauthorizedAccessException("The CiAi ingress JWT must not contain duplicate JSON properties.");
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

    private static string RequiredString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
            throw new UnauthorizedAccessException($"The CiAi ingress token is missing required claim '{name}'.");
        return value.GetString()!;
    }

    private static DateTimeOffset RequiredUnixTime(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || !value.TryGetInt64(out var seconds))
            throw new UnauthorizedAccessException($"The CiAi ingress token claim '{name}' must be an integer Unix timestamp.");
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new UnauthorizedAccessException($"The CiAi ingress token claim '{name}' is outside the supported range.", exception);
        }
    }

    private static byte[] DecodeBase64Url(string value)
    {
        if (value.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
            throw new FormatException("Invalid base64url character.");
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 += new string('=', (4 - base64.Length % 4) % 4);
        return Convert.FromBase64String(base64);
    }

    private static string ValidateIdentity(string value, string parameterName, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength ||
            value.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new ArgumentException("Configured identities must be bounded, non-empty, and contain no whitespace or control characters.", parameterName);
        return value;
    }

    private static void ValidateRepository(string repository)
    {
        if (string.IsNullOrWhiteSpace(repository) || repository.Length > 256 ||
            repository.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new ArgumentException("A repository must use bounded owner/name identity.", nameof(repository));
        var parts = repository.Split('/');
        if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("A repository must use bounded owner/name identity.", nameof(repository));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            foreach (var key in _keysById.Values)
                key.Dispose();
            _keysById.Clear();
            _disposed = true;
        }
    }
}

/// <summary>Verified identity and repository scope from a host-issued CiAi ingress JWT.</summary>
public sealed record CiAiArtifactIngressTokenClaims(
    string Issuer,
    string SenderIdentity,
    string ReceiverIdentity,
    string TokenId,
    string TargetRepository,
    DateTimeOffset IssuedAt,
    DateTimeOffset NotBefore,
    DateTimeOffset ExpiresAt);
