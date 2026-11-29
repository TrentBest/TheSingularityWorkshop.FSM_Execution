using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TheSingularityWorkshop.Execution.GitHubHost;

/// <summary>One file in the exact source manifest presented for human approval.</summary>
public sealed record CandidateIntroductionFile(string Path, string ContentSha256);

/// <summary>
/// Immutable request to consume a one-shot human approval for one exact candidate introduction.
/// The host must authenticate the receipt and atomically mark it consumed before returning.
/// </summary>
public sealed record CandidateIntroductionApprovalRequest(
    string TaskId,
    string Repository,
    string BaseSha,
    string CandidateBranch,
    string Operation,
    string ManifestSha256,
    IReadOnlyList<CandidateIntroductionFile> Files)
{
    public const string IntroduceOperation = "IntroduceToIsolatedFeatureBranch";

    public static string ComputeManifestDigest(IReadOnlyList<CandidateIntroductionFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count is < 1 or > 128)
            throw new ArgumentException("A candidate manifest must contain between 1 and 128 files.", nameof(files));
        var ordered = files.OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
        if (ordered.Select(file => file.Path).Distinct(StringComparer.Ordinal).Count() != ordered.Length)
            throw new ArgumentException("A candidate manifest cannot contain duplicate paths.", nameof(files));
        foreach (var file in ordered)
        {
            if (string.IsNullOrWhiteSpace(file.Path) || file.Path.Length > 512 ||
                file.Path.StartsWith('/') || file.Path.Contains('\\') || file.Path.Contains(':') || file.Path.Contains('%') ||
                file.Path.Any(char.IsControl) ||
                file.Path.Split('/').Any(segment => segment.Length == 0 || segment is "." or "..") ||
                file.ContentSha256 is not { Length: 64 } || !file.ContentSha256.All(Uri.IsHexDigit))
                throw new ArgumentException("A candidate manifest entry is invalid.", nameof(files));
        }
        // Match CiAiDevelopmentCandidate.ManifestSha256 exactly: ordinal path order,
        // path + NUL + lowercase content digest, with newline-delimited entries.
        var canonical = string.Join("\n", ordered.Select(file =>
            $"{file.Path}\0{file.ContentSha256.ToLowerInvariant()}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    public string ComputeRequestDigest()
    {
        ArgumentNullException.ThrowIfNull(Files);
        var actualManifestDigest = ComputeManifestDigest(Files);
        if (!string.Equals(ManifestSha256, actualManifestDigest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Candidate approval request manifest digest does not match its file entries.");
        var canonical = JsonSerializer.Serialize(new
        {
            taskId = TaskId,
            repository = Repository.ToLowerInvariant(),
            baseSha = BaseSha.ToLowerInvariant(),
            candidateBranch = CandidateBranch,
            operation = Operation,
            manifestSha256 = ManifestSha256.ToLowerInvariant(),
            files = Files.OrderBy(file => file.Path, StringComparer.Ordinal)
                .Select(file => new { path = file.Path, contentSha256 = file.ContentSha256.ToLowerInvariant() })
                .ToArray()
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}

/// <summary>
/// Host-authenticated proof that a specific candidate-introduction approval was consumed once.
/// The request digest binds the receipt to the full repository/base/ref/manifest operation.
/// </summary>
public sealed record ConsumedCandidateIntroductionApproval(
    string ReceiptId,
    string CandidateId,
    string RequestDigest,
    DateTimeOffset ConsumedAt);

/// <summary>
/// Trusted host port for atomic one-shot receipt consumption and durable outcome recording.
/// Implementations must resolve exactly one persisted candidate for the task/repository/base/manifest,
/// verify the receipt's CandidateId and exact AllowedPaths against that candidate, authenticate
/// issuer/approver/signature/expiry, reject replay, and persist consumption before returning.
/// This is not an approval queue or a model-callable capability.
/// </summary>
public interface ICandidateIntroductionApprovalConsumer
{
    ValueTask<ConsumedCandidateIntroductionApproval> ConsumeAsync(
        CandidateIntroductionApprovalRequest request,
        CancellationToken cancellationToken);

    ValueTask RecordOutcomeAsync(
        ConsumedCandidateIntroductionApproval consumption,
        string resultingCommitSha,
        CancellationToken cancellationToken);
}
