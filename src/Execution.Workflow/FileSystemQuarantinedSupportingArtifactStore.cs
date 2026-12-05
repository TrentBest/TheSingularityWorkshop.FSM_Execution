using System.Security.Cryptography;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Immutable, content-addressed storage for the research and documentation bytes
/// referenced by quarantined development-group revisions.
/// </summary>
public interface IQuarantinedSupportingArtifactStore
{
    string Put(ReadOnlySpan<byte> content);
    byte[] Get(string sha256);
}

/// <summary>
/// File-system implementation whose object names are lowercase SHA-256 digests.
/// Objects are write-once, verified on both insertion and retrieval, and never
/// garbage-collected by this type.
/// </summary>
public sealed class FileSystemQuarantinedSupportingArtifactStore : IQuarantinedSupportingArtifactStore
{
    public const int DefaultMaximumArtifactBytes = 16 * 1024 * 1024;
    private readonly string _root;
    private readonly int _maximumArtifactBytes;

    public FileSystemQuarantinedSupportingArtifactStore(
        string rootDirectory, int maximumArtifactBytes = DefaultMaximumArtifactBytes)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            throw new ArgumentException("An artifact-store directory is required.", nameof(rootDirectory));
        if (maximumArtifactBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumArtifactBytes));
        _root = Path.GetFullPath(rootDirectory);
        _maximumArtifactBytes = maximumArtifactBytes;
        Directory.CreateDirectory(_root);
    }

    public string Put(ReadOnlySpan<byte> content)
    {
        if (content.Length > _maximumArtifactBytes)
            throw new ArgumentOutOfRangeException(nameof(content), "Supporting artifact exceeds the configured size limit.");

        var digest = Hash(content);
        var destination = GetObjectPath(digest);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (File.Exists(destination))
        {
            VerifyExisting(destination, digest);
            return digest;
        }

        var temporary = Path.Combine(Path.GetDirectoryName(destination)!,
            $".{digest}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            try
            {
                File.Move(temporary, destination, overwrite: false);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // Another writer may have won the same content-addressed insertion.
                VerifyExisting(destination, digest);
            }

            VerifyExisting(destination, digest);
            return digest;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public byte[] Get(string sha256)
    {
        ValidateDigest(sha256);
        sha256 = sha256.ToLowerInvariant();
        var path = GetObjectPath(sha256);
        if (!File.Exists(path))
            throw new FileNotFoundException("The supporting artifact is not retained.", path);

        var info = new FileInfo(path);
        if (info.Length > _maximumArtifactBytes)
            throw new InvalidDataException("The retained supporting artifact exceeds the configured size limit.");

        var bytes = File.ReadAllBytes(path);
        if (!FixedEquals(Hash(bytes), sha256))
            throw new InvalidDataException("The retained supporting artifact failed SHA-256 verification.");
        return bytes;
    }

    private string GetObjectPath(string digest) =>
        Path.Combine(_root, digest[..2], digest[2..]);

    private void VerifyExisting(string path, string digest)
    {
        var info = new FileInfo(path);
        if (info.Length > _maximumArtifactBytes)
            throw new InvalidDataException("The existing supporting artifact exceeds the configured size limit.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (!FixedEquals(actual, digest))
            throw new InvalidDataException("A content-addressed artifact path contains bytes with the wrong digest.");
    }

    private static string Hash(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static void ValidateDigest(string digest)
    {
        if (digest is null || digest.Length != 64 ||
            digest.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A supporting artifact identifier must be a SHA-256 hexadecimal digest.", nameof(digest));
    }

    private static bool FixedEquals(string left, string right) =>
        left.Length == right.Length &&
        CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(left), Convert.FromHexString(right));
}

/// <summary>
/// The exact opaque candidate bytes and exact supporting artifact bytes covered
/// by one approved development-group revision.
/// </summary>
public sealed record ApprovedDevelopmentGroupReviewBundle(
    ApprovedDevelopmentGroupPayload Candidate,
    IReadOnlyDictionary<string, byte[]> SupportingArtifacts);
