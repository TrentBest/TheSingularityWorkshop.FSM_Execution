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

    public string ComputeRequestDigest()
    {
        var canonical = JsonSerializer.Serialize(new
        {
            taskId = TaskId,
            repository = Repository.ToLowerInvariant(),
            baseSha = BaseSha.ToLowerInvariant(),
            candidateBranch = CandidateBranch,
            operation = Operation,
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
/// Implementations must authenticate issuer/approver and expiry, reject replay, and persist
/// consumption before returning. This is not an approval queue or a model-callable capability.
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
