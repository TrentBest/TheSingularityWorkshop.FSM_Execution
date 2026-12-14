using System.Security.Cryptography;
using System.Text.Json;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Verifies host-action receipts with issuer-pinned ECDSA SubjectPublicKeyInfo keys.
/// The host keeps private signing keys outside Execution; this verifier stores public keys only.
/// </summary>
public sealed class EcdsaHostTaskActionReceiptVerifier : IHostTaskActionReceiptVerifier, IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ECDsa> _publicKeys = new(StringComparer.Ordinal);
    private bool _disposed;

    public EcdsaHostTaskActionReceiptVerifier(IReadOnlyDictionary<string, string> publicKeysByIssuer)
    {
        ArgumentNullException.ThrowIfNull(publicKeysByIssuer);
        if (publicKeysByIssuer.Count is < 1 or > 32)
            throw new ArgumentException("Between one and 32 trusted host issuers must be configured.", nameof(publicKeysByIssuer));

        try
        {
            foreach (var (issuer, pem) in publicKeysByIssuer)
            {
                if (string.IsNullOrWhiteSpace(issuer) || issuer.Length > 128 || issuer.Any(char.IsControl) ||
                    string.IsNullOrWhiteSpace(pem) || pem.Length > 8192)
                    throw new ArgumentException("Host issuer and public-key entries must be bounded and non-empty.", nameof(publicKeysByIssuer));
                if (_publicKeys.ContainsKey(issuer))
                    throw new ArgumentException($"Duplicate host issuer '{issuer}'.", nameof(publicKeysByIssuer));

                var key = ECDsa.Create();
                try
                {
                    key.ImportFromPem(pem);
                    if (key.KeySize < 256)
                        throw new ArgumentException($"Host issuer '{issuer}' must use an ECDSA key of at least 256 bits.", nameof(publicKeysByIssuer));
                    _publicKeys.Add(issuer, key);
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
    /// Loads a JSON object mapping trusted issuer IDs to PEM SubjectPublicKeyInfo values.
    /// The file contains public keys only; private signing keys must remain with the host issuer.
    /// </summary>
    public static EcdsaHostTaskActionReceiptVerifier LoadFromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A host-action trust file path is required.", nameof(path));
        var fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length is <= 0 or > 65536)
            throw new InvalidDataException("Host-action trust file must exist and be between 1 and 65,536 bytes.");
        var keys = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fullPath))
            ?? throw new InvalidDataException("Host-action trust file must contain an issuer-to-PEM JSON object.");
        try
        {
            return new EcdsaHostTaskActionReceiptVerifier(keys);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("Host-action trust file contains an invalid issuer or public key.", exception);
        }
    }

    public bool IsTrustedIssuer(string issuer)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _publicKeys.ContainsKey(issuer);
        }
    }

    public bool VerifySignature(string issuer, ReadOnlyMemory<byte> signingPayload, string signature)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_publicKeys.TryGetValue(issuer, out var key) || string.IsNullOrWhiteSpace(signature))
                return false;
            byte[] signatureBytes;
            try
            {
                signatureBytes = Convert.FromBase64String(signature);
            }
            catch (FormatException)
            {
                return false;
            }
            if (signatureBytes.Length is < 8 or > 1024)
                return false;

            try
            {
                return key.VerifyData(signingPayload.Span, signatureBytes, HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence);
            }
            catch (Exception exception) when (exception is CryptographicException or ArgumentException)
            {
                return false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            foreach (var key in _publicKeys.Values)
                key.Dispose();
            _publicKeys.Clear();
            _disposed = true;
        }
    }
}
