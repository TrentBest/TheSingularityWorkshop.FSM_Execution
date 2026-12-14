using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class WorkTaskCoordinatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 30, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SubmitValidatesAndRetainsVersionedTaskProvenance()
    {
        using var coordinator = new WorkTaskCoordinator();
        var snapshot = coordinator.Submit(Request());
        Assert.Equal(1, snapshot.Request.SchemaVersion);
        Assert.Equal("TrentBest/TheSingularityWorkshop.Execution", snapshot.Request.Repository);
        Assert.Equal(WorkTaskStatus.Queued, snapshot.Status);
        Assert.Empty(snapshot.Events);
    }

    [Fact]
    public void ClaimConflictAndExpiredLeaseAreDeterministic()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        var claimed = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(2), Now);
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Claim("execution-8", "agent-b", TimeSpan.FromMinutes(2), Now.AddMinutes(1)));
        var reclaimed = coordinator.Claim("execution-8", "agent-b", TimeSpan.FromMinutes(2), Now.AddMinutes(3));
        Assert.Equal("agent-b", reclaimed.Lease!.AgentId);
        Assert.Equal(2, reclaimed.Events.Count);
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", claimed.Lease!.LeaseId,
                WorkTaskStatus.Investigating, Now.AddMinutes(3), "stale owner"));
    }

    [Fact]
    public void SameStateTransitionsAreRejectedButExpiredClaimCanBeReclaimed()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        var first = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(1), Now);
        Assert.Throws<InvalidOperationException>(() => coordinator.Transition("execution-8",
            first.Lease!.LeaseId, WorkTaskStatus.Claimed, Now.AddSeconds(1), "duplicate state"));

        var reclaimed = coordinator.Claim("execution-8", "agent-b",
            TimeSpan.FromMinutes(1), Now.AddMinutes(2));
        Assert.Equal(WorkTaskStatus.Claimed, reclaimed.Status);
        Assert.Equal(2, reclaimed.Events.Count);
        Assert.Equal(WorkTaskStatus.Claimed, reclaimed.Events[^1].Previous);
        Assert.Equal(WorkTaskStatus.Claimed, reclaimed.Events[^1].Current);
    }

    [Fact]
    public void RestoreReplaysDurableTaskHistoryIntoFsmApiBeforeResuming()
    {
        using var original = new WorkTaskCoordinator();
        original.Submit(Request());
        var lease = original.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(10), Now).Lease!;
        var investigating = original.Transition("execution-8", lease.LeaseId,
            WorkTaskStatus.Investigating, Now.AddSeconds(1), "inspect issue");

        using var restored = new WorkTaskCoordinator();
        restored.Restore(investigating);

        Assert.Equal(WorkTaskStatus.Investigating, restored.GetSnapshot("execution-8").Status);
        var resumed = restored.Transition("execution-8", lease.LeaseId,
            WorkTaskStatus.Implementing, Now.AddSeconds(2), "resume after replay");
        Assert.Equal(WorkTaskStatus.Implementing, resumed.Status);
        Assert.Equal(3, resumed.Events.Count);
    }

    [Fact]
    public void ExpiredCodeRedLeaseCannotBeReclaimed()
    {
        using var coordinator = new WorkTaskCoordinator(new TestRecoveryReceiptVerifier());
        coordinator.Submit(Request());
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(1), Now).Lease!;
        coordinator.Transition("execution-8", lease.LeaseId, WorkTaskStatus.Investigating,
            Now.AddSeconds(1), "inspect");
        coordinator.Transition("execution-8", lease.LeaseId, WorkTaskStatus.Implementing,
            Now.AddSeconds(2), "implement");
        coordinator.Transition("execution-8", lease.LeaseId, WorkTaskStatus.Validating,
            Now.AddSeconds(3), "validate");
        var codeRed = coordinator.Transition("execution-8", lease.LeaseId, WorkTaskStatus.CodeRed,
            Now.AddSeconds(4), "validation blocked");

        Assert.Throws<InvalidOperationException>(() => coordinator.Claim("execution-8",
            "agent-b", TimeSpan.FromMinutes(1), Now.AddMinutes(2)));

        var after = coordinator.GetSnapshot("execution-8");
        Assert.Equal(WorkTaskStatus.CodeRed, after.Status);
        Assert.Equal(codeRed.Lease, after.Lease);
        Assert.Equal(codeRed.Events, after.Events);
    }

    [Fact]
    public void LifecycleTransitionsAreValidatedAndAudited()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.ReviewReady, Now, "skip steps"));
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, Now, "inspect issue");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing, Now, "implement bounded slice");
        var validating = coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating, Now, "run checks");
        Assert.Equal(1, validating.Attempt);
        Assert.Equal(4, validating.Events.Count);
        Assert.Equal(4L, validating.Events[^1].Sequence);
    }

    [Fact]
    public void LifecycleEventsRejectTimeRegressionBeforeMutatingTaskState()
    {
        using var transitionCoordinator = new WorkTaskCoordinator();
        transitionCoordinator.Submit(Request());
        var transitionLease = transitionCoordinator.Claim("execution-8", "agent-a",
            TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        transitionCoordinator.Transition("execution-8", transitionLease,
            WorkTaskStatus.Investigating, Now.AddSeconds(2), "inspect");

        var beforeTransition = transitionCoordinator.GetSnapshot("execution-8");
        var transitionError = Assert.Throws<InvalidOperationException>(() =>
            transitionCoordinator.Transition("execution-8", transitionLease,
                WorkTaskStatus.Implementing, Now.AddSeconds(1), "time regression"));
        Assert.Contains("precede", transitionError.Message, StringComparison.Ordinal);
        var afterTransition = transitionCoordinator.GetSnapshot("execution-8");
        Assert.Equal(beforeTransition.Status, afterTransition.Status);
        Assert.Equal(beforeTransition.Events, afterTransition.Events);

        using var evidenceCoordinator = new WorkTaskCoordinator();
        evidenceCoordinator.Submit(Request());
        var evidenceLease = evidenceCoordinator.Claim("execution-8", "agent-a",
            TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        evidenceCoordinator.Transition("execution-8", evidenceLease,
            WorkTaskStatus.Investigating, Now, "inspect");
        evidenceCoordinator.Transition("execution-8", evidenceLease,
            WorkTaskStatus.Implementing, Now, "implement");
        evidenceCoordinator.Transition("execution-8", evidenceLease,
            WorkTaskStatus.Validating, Now.AddSeconds(2), "validate");
        var attempt = SuccessfulAttempt();
        var beforeDecision = evidenceCoordinator.GetSnapshot("execution-8");

        var decisionError = Assert.Throws<InvalidOperationException>(() =>
            evidenceCoordinator.ApplyRepairDecision("execution-8", evidenceLease,
                Array.Empty<WorkTaskRepairAttempt>(), attempt, Expectation(attempt),
                TimeSpan.FromMinutes(30), Now.AddSeconds(1)));
        Assert.Contains("precede", decisionError.Message, StringComparison.Ordinal);
        var afterDecision = evidenceCoordinator.GetSnapshot("execution-8");
        Assert.Equal(beforeDecision.Status, afterDecision.Status);
        Assert.Equal(beforeDecision.Events, afterDecision.Events);
    }

    [Fact]
    public void RetryBudgetExhaustionBlocksInsteadOfLooping()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request(maximumAttempts: 1));
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, Now, "inspect");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing, Now, "change");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating, Now, "validate");
        var attempt = FailedAttempt();
        var blocked = coordinator.ApplyRepairDecision("execution-8", lease,
            Array.Empty<WorkTaskRepairAttempt>(), attempt, Expectation(attempt),
            TimeSpan.FromMinutes(30), Now.AddMinutes(3));
        Assert.Equal(WorkTaskStatus.Blocked, blocked.Status);
        Assert.Equal(1, blocked.Attempt);
    }


    [Fact]
    public void RetryBudgetCannotBeBypassedThroughCodeRed()
    {
        using var coordinator = new WorkTaskCoordinator(new TestRecoveryReceiptVerifier());
        coordinator.Submit(Request(maximumAttempts: 1));
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, Now, "inspect");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing, Now, "implement");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating, Now, "validate first attempt");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.CodeRed, Now, "validation blocked");
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing, Now, "skip recovery investigation"));
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating, Now, "skip recovery investigation"));
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, Now, "unsigned recovery"));
        var incident = TestIncident();
        var receipt = TestReceipt(taskEventSequence: 5, incidentSequence: incident.Sequence);
        var recovered = coordinator.RecoverFromCodeRed("execution-8", lease, incident, receipt,
            Now.AddMinutes(1), "resume after host approval");
        Assert.Equal(WorkTaskStatus.Investigating, recovered.Status);
        Assert.Equal(receipt.ReceiptId, recovered.Events[^1].ApprovalReceiptId);
        Assert.Equal(receipt.Principal, recovered.Events[^1].ApprovalPrincipal);
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing,
            Now.AddMinutes(1).AddSeconds(1), "resume bounded repair");
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating,
                Now.AddMinutes(1).AddSeconds(2), "attempt beyond budget"));
        Assert.Equal(1, coordinator.GetSnapshot("execution-8").Attempt);
    }

    [Fact]
    public void ClaimAndTransitionRejectDefaultTimestamps()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        Assert.Throws<ArgumentException>(() =>
            coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(5), default));
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(5), Now).Lease!.LeaseId;
        Assert.Throws<ArgumentException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, default, "invalid time"));
    }

    [Fact]
    public void DuplicateTaskAndUnsafeScopeAreRejected()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        Assert.Throws<InvalidOperationException>(() => coordinator.Submit(Request()));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request(paths: new[] { "../secrets" })));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request(baseSha: "abc")));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request(paths: new[] { "C:/outside" })));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request() with { Repository = null! }));
    }

    [Fact]
    public void TaskEnvelopeBoundsRejectOversizedIdentifiersAndScopes()
    {
        using var coordinator = new WorkTaskCoordinator();
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request(taskId: new string('t', 129))));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request(correlationId: new string('c', 129))));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request(paths:
            Enumerable.Range(0, 129).Select(index => $"src/{index}").ToArray())));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request(paths:
            new[] { new string('p', 513) })));
        Assert.Throws<ArgumentException>(() => coordinator.Submit(Request() with
            { TaskId = "bad\u0001task" }));
    }

    [Fact]
    public void LeaseAndAuditMetadataBoundsRejectOversizedOrControlCharacters()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        Assert.Throws<ArgumentException>(() => coordinator.Claim("execution-8",
            new string('a', 129), TimeSpan.FromMinutes(5), Now));
        Assert.Throws<ArgumentException>(() => coordinator.Claim("execution-8",
            "bad\u0001agent", TimeSpan.FromMinutes(5), Now));

        var lease = coordinator.Claim("execution-8", "agent-a",
            TimeSpan.FromMinutes(5), Now).Lease!.LeaseId;
        Assert.Throws<ArgumentException>(() => coordinator.Transition("execution-8", lease,
            WorkTaskStatus.Investigating, Now, new string('r', 2049)));
        Assert.Throws<ArgumentException>(() => coordinator.Transition("execution-8", lease,
            WorkTaskStatus.Investigating, Now, "bad\u0001reason"));
    }

    [Fact]
    public void ReviewReadyCannotBeAssertedByAnOrdinaryLifecycleTransition()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, Now, "inspect");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing, Now, "implement");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating, Now, "validate");
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.ReviewReady, Now, "claim success"));
        coordinator.Transition("execution-8", lease, WorkTaskStatus.CodeRed, Now, "urgent blocker");
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.Transition("execution-8", lease, WorkTaskStatus.ReviewReady, Now, "bypass CI from CODE RED"));
    }

    [Fact]
    public void ExactSuccessfulCiEvidenceIsRequiredToReachReviewReady()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, Now, "inspect");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing, Now, "implement");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating, Now, "validate");
        var attempt = SuccessfulAttempt();
        var wrongExpectation = Expectation(attempt) with { CandidateSha = new string('b', 40) };
        var rejected = coordinator.ApplyRepairDecision("execution-8", lease,
            Array.Empty<WorkTaskRepairAttempt>(), attempt, wrongExpectation,
            TimeSpan.FromMinutes(30), Now.AddMinutes(3));
        Assert.Equal(WorkTaskStatus.Blocked, rejected.Status);
        Assert.Equal("repair.evidence-provenance-mismatch", rejected.Events[^1].Reason.Split(':')[0]);
    }

    [Fact]
    public void TerminalHandoffReleasesLease()
    {
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(Request());
        var lease = coordinator.Claim("execution-8", "agent-a", TimeSpan.FromMinutes(10), Now).Lease!.LeaseId;
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Investigating, Now, "inspect");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Implementing, Now, "implement");
        coordinator.Transition("execution-8", lease, WorkTaskStatus.Validating, Now, "validate");
        var attempt = SuccessfulAttempt();
        coordinator.ApplyRepairDecision("execution-8", lease, Array.Empty<WorkTaskRepairAttempt>(),
            attempt, Expectation(attempt), TimeSpan.FromMinutes(30), Now.AddMinutes(3));
        var handedOff = coordinator.Transition("execution-8", lease, WorkTaskStatus.HandedOff, Now.AddMinutes(4), "draft PR ready");
        Assert.Equal(WorkTaskStatus.HandedOff, handedOff.Status);
        Assert.Null(handedOff.Lease);
        Assert.Equal(6, handedOff.Events.Count);
    }

    private static CodeRedIncident TestIncident() => new(1, "incident-8",
        "TrentBest/TheSingularityWorkshop.Execution", "execution-8", 8, "correlation-8",
        "agent-a", "implementation", "Investigating CI failure", "work/code-red-task-lifecycle",
        new string('a', 40), null, null, CodeRedSeverity.Critical, "Validation blocked", 1,
        Now, Now, null, true);

    private static CodeRedRecoveryApprovalReceipt TestReceipt(long taskEventSequence, long incidentSequence) =>
        new(1, "receipt-8", "test-host", "human-reviewer", "execution-8", "incident-8",
            taskEventSequence, incidentSequence, CodeRedRecoveryAction.ResumeInvestigation,
            Now, Now.AddMinutes(5), "signed-test-receipt");

    private sealed class TestRecoveryReceiptVerifier : ICodeRedRecoveryReceiptVerifier
    {
        public bool IsTrustedIssuer(string issuer) => issuer == "test-host";
        public bool VerifySignature(string issuer, ReadOnlyMemory<byte> signingPayload, string signature) =>
            issuer == "test-host" && signature == "signed-test-receipt" && !signingPayload.IsEmpty;
    }

    private static WorkTaskRepairAttempt FailedAttempt() =>
        new(1, "execution-8", "correlation-8", "TrentBest/TheSingularityWorkshop.Execution",
            "work/code-red-task-lifecycle", ".github/workflows/build.yml", Now, 1,
            new string('a', 40), 1001, 1, new string('e', 64), true, false, true,
            new string('d', 64), Now.AddMinutes(1), Now.AddMinutes(2));

    private static WorkTaskRepairAttempt SuccessfulAttempt() =>
        new(1, "execution-8", "correlation-8", "TrentBest/TheSingularityWorkshop.Execution",
            "work/code-red-task-lifecycle", ".github/workflows/build.yml", Now, 1,
            new string('a', 40), 1001, 1, new string('f', 64), true, true, false,
            null, Now.AddMinutes(1), Now.AddMinutes(2));

    private static WorkTaskRepairEvidenceExpectation Expectation(WorkTaskRepairAttempt attempt) =>
        new(attempt.TaskId, attempt.CorrelationId, attempt.Repository, attempt.Branch,
            attempt.WorkflowPath, attempt.CandidateSha, attempt.TaskStartedAt);

    private static WorkTaskRequest Request(int maximumAttempts = 3, IReadOnlyList<string>? paths = null,
        string? baseSha = null, string taskId = "execution-8", string correlationId = "correlation-8") =>
        new(1, taskId, correlationId, "TrentBest/TheSingularityWorkshop.Execution", 8,
            "https://github.com/TrentBest/TheSingularityWorkshop.Execution/issues/8",
            baseSha ?? new string('a', 40), paths ?? new[] { "src/Execution.Workflow", "tests/Execution.Workflow.Tests" },
            maximumAttempts);
}
