using System.Text;
using TheSingularityWorkshop.Execution.GitHubHost;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CandidateIntroductionApprovalConsumerTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-29T06:30:00Z");
    private static readonly string CandidateId = "candidate_" + new string('a', 64);
    private static readonly string CommitSha = new string('b', 40);

    [Fact]
    public async Task ConsumesReceiptOnceAndPersistsExactResultingCommit()
    {
        var path = NewJournalPath();
        var store = new JsonlCandidateIntroductionApprovalConsumptionStore(path);
        var authority = new TestReceiptAuthority();
        var consumer = new JsonlCandidateIntroductionApprovalConsumer(authority, store, () => Now);
        var request = CreateRequest();

        var consumed = await consumer.ConsumeAsync(request, CancellationToken.None);

        Assert.Equal("receipt-1", consumed.ReceiptId);
        Assert.Equal(CandidateId, consumed.CandidateId);
        Assert.Equal(request.ComputeRequestDigest(), consumed.RequestDigest);
        Assert.Single(store.GetUnresolvedOutcomes());
        Assert.Single(new JsonlCandidateIntroductionApprovalConsumptionStore(path).GetUnresolvedOutcomes());
        await consumer.RecordOutcomeAsync(consumed, CommitSha, CancellationToken.None);

        var reopened = new JsonlCandidateIntroductionApprovalConsumptionStore(path);
        Assert.Equal(CommitSha, reopened.GetResultingCommitSha("receipt-1"));
        Assert.Empty(reopened.GetUnresolvedOutcomes());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            async () => await new JsonlCandidateIntroductionApprovalConsumer(
                authority, reopened, () => Now).ConsumeAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task RejectsAuthorityProofBoundToDifferentCandidateRequest()
    {
        var store = new JsonlCandidateIntroductionApprovalConsumptionStore(NewJournalPath());
        var authority = new TestReceiptAuthority(returnWrongDigest: true);
        var consumer = new JsonlCandidateIntroductionApprovalConsumer(authority, store, () => Now);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            async () => await consumer.ConsumeAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task OutcomeRecordingIsIdempotentButCannotChangeResultingCommit()
    {
        var store = new JsonlCandidateIntroductionApprovalConsumptionStore(NewJournalPath());
        var consumer = new JsonlCandidateIntroductionApprovalConsumer(
            new TestReceiptAuthority(), store, () => Now);
        var consumed = await consumer.ConsumeAsync(CreateRequest(), CancellationToken.None);

        await consumer.RecordOutcomeAsync(consumed, CommitSha, CancellationToken.None);
        await consumer.RecordOutcomeAsync(consumed, CommitSha, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await consumer.RecordOutcomeAsync(consumed, new string('c', 40), CancellationToken.None));
    }

    [Fact]
    public async Task OutcomeCannotBeRecordedBeforeReceiptConsumption()
    {
        var store = new JsonlCandidateIntroductionApprovalConsumptionStore(NewJournalPath());
        var consumer = new JsonlCandidateIntroductionApprovalConsumer(
            new TestReceiptAuthority(), store, () => Now);
        var consumed = await consumer.ConsumeAsync(CreateRequest(), CancellationToken.None);

        Assert.Throws<ArgumentException>(() =>
            store.RecordOutcome(consumed, CommitSha, Now.AddTicks(-1)));
        Assert.Single(store.GetUnresolvedOutcomes());
    }

    [Fact]
    public async Task RejectsExpiredReceiptBeforeConsumption()
    {
        var store = new JsonlCandidateIntroductionApprovalConsumptionStore(NewJournalPath());
        var authority = new TestReceiptAuthority(expiresAt: Now);
        var consumer = new JsonlCandidateIntroductionApprovalConsumer(authority, store, () => Now);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            async () => await consumer.ConsumeAsync(CreateRequest(), CancellationToken.None));
    }

    private static CandidateIntroductionApprovalRequest CreateRequest()
    {
        var file = new CandidateIntroductionFile("src/Example.cs", new string('d', 64));
        var files = Array.AsReadOnly(new[] { file });
        return new CandidateIntroductionApprovalRequest(
            "task-123", "TrentBest/Sample", new string('e', 40), "agents/task-123",
            CandidateIntroductionApprovalRequest.IntroduceOperation,
            CandidateIntroductionApprovalRequest.ComputeManifestDigest(files), files);
    }

    private static string NewJournalPath() => Path.Combine(
        Path.GetTempPath(), "CandidateIntroductionApprovalTests",
        Guid.NewGuid().ToString("N") + ".jsonl");

    private sealed class TestReceiptAuthority(
        bool returnWrongDigest = false,
        DateTimeOffset? expiresAt = null) : ICandidateIntroductionApprovalReceiptAuthority
    {
        public ValueTask<VerifiedCandidateIntroductionApproval> ValidateAsync(
            CandidateIntroductionApprovalRequest request,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            var grant = new VerifiedCandidateIntroductionApproval(
                "receipt-1", CandidateId,
                returnWrongDigest ? new string('0', 64) : request.ComputeRequestDigest(),
                "authenticated-human", Now.AddMinutes(-1), expiresAt ?? Now.AddMinutes(5));
            return ValueTask.FromResult(grant);
        }
    }
}
