using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class AutonomousDevelopmentStatusProjectionTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 5, 18, 0, 0, TimeSpan.Zero);
    private static readonly string Sha = new('a', 40);

    [Fact]
    public void ProjectionIncludesConsumedApprovalProvenanceWithoutReceiptPayload()
    {
        var snapshot = CreateApprovedRecoverySnapshot();
        var projection = AutonomousDevelopmentStatusProjection.Create(snapshot, Start.AddMinutes(6));

        Assert.NotNull(projection.LatestApproval);
        Assert.Equal("receipt-1", projection.LatestApproval.ReceiptId);
        Assert.Equal("test-host", projection.LatestApproval.Issuer);
        Assert.Equal("human-reviewer", projection.LatestApproval.Principal);
        Assert.Equal("incident-1", projection.LatestApproval.IncidentId);
        Assert.Equal(1, projection.LatestApproval.IncidentSequence);
        Assert.Equal(5, projection.LatestApproval.TaskEventSequence);
        Assert.Equal(Start.AddMinutes(5), projection.LatestApproval.ConsumedAt);
    }

    [Fact]
    public void ProjectionRejectsApprovalMetadataWithoutItsValidatedReceipt()
    {
        var snapshot = CreateApprovedRecoverySnapshot();
        var recoveryEvent = snapshot.Events[^1];
        var malformed = snapshot with
        {
            Events = snapshot.Events.Take(snapshot.Events.Count - 1)
                .Append(recoveryEvent with { ApprovalReceipt = null })
                .ToArray()
        };

        Assert.Throws<ArgumentException>(() =>
            AutonomousDevelopmentStatusProjection.Create(malformed, Start.AddMinutes(6)));
    }

    private static WorkTaskSnapshot CreateApprovedRecoverySnapshot()
    {
        var coordinator = new WorkTaskCoordinator(new TestRecoveryReceiptVerifier());
        coordinator.Submit(new WorkTaskRequest(1, "task-1", "corr-1",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", 8,
            "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/8",
            Sha, new[] { "src/Execution.Workflow" }, 3));
        var lease = coordinator.Claim("task-1", "agent-a", TimeSpan.FromMinutes(30), Start).Lease!;
        coordinator.Transition("task-1", lease.LeaseId, WorkTaskStatus.Investigating,
            Start.AddSeconds(1), "inspect");
        coordinator.Transition("task-1", lease.LeaseId, WorkTaskStatus.Implementing,
            Start.AddSeconds(2), "implement");
        coordinator.Transition("task-1", lease.LeaseId, WorkTaskStatus.Validating,
            Start.AddSeconds(3), "validate");
        coordinator.Transition("task-1", lease.LeaseId, WorkTaskStatus.CodeRed,
            Start.AddSeconds(4), "validation requires human review");

        var incident = new CodeRedIncident(1, "incident-1",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", "task-1", 8, "corr-1",
            "agent-a", "implementation", "Review failed CI evidence", "work/code-red-task-lifecycle",
            Sha, null, null, CodeRedSeverity.Critical, "Validation blocked", 1,
            Start.AddMinutes(5), Start.AddMinutes(5), null, true);
        var receipt = new CodeRedRecoveryApprovalReceipt(1, "receipt-1", "test-host",
            "human-reviewer", "task-1", "incident-1", 5, 1,
            CodeRedRecoveryAction.ResumeInvestigation, Start.AddMinutes(5),
            Start.AddMinutes(10), "signed-test-receipt");

        return coordinator.RecoverFromCodeRed("task-1", lease.LeaseId, incident, receipt,
            Start.AddMinutes(5), "resume after host approval");
    }

    private sealed class TestRecoveryReceiptVerifier : ICodeRedRecoveryReceiptVerifier
    {
        public bool IsTrustedIssuer(string issuer) => issuer == "test-host";

        public bool VerifySignature(string issuer, ReadOnlyMemory<byte> signingPayload, string signature) =>
            issuer == "test-host" && signature == "signed-test-receipt" && !signingPayload.IsEmpty;
    }

    private static WorkTaskCoordinator CreateCoordinator()
    {
        var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(new WorkTaskRequest(1, "task-1", "corr-1",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", 8,
            "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/8",
            Sha, new[] { "src/Execution.Workflow" }, 3));
        return coordinator;
    }

    [Fact]
    public void QueuedProjectionIsVersionedAndContainsNoLeaseOrActionCapability()
    {
        var snapshot = CreateCoordinator().GetSnapshot("task-1");

        var projection = AutonomousDevelopmentStatusProjection.Create(snapshot, Start);

        Assert.Equal(AutonomousDevelopmentStatusProjection.CurrentSchemaVersion, projection.SchemaVersion);
        Assert.Equal(Start, projection.ObservedAt);
        Assert.Equal("task-1", projection.TaskId);
        Assert.Equal("corr-1", projection.CorrelationId);
        Assert.Equal(WorkTaskStatus.Queued, projection.Status);
        Assert.Equal(0, projection.EventSequence);
        Assert.Null(projection.AgentId);
        Assert.Null(projection.LeaseExpiresAt);
        Assert.False(projection.LeaseActive);
        Assert.Null(projection.LatestApproval);
    }

    [Fact]
    public void ActiveProjectionReportsLeaseFreshnessAndLatestEventProvenance()
    {
        var coordinator = CreateCoordinator();
        var lease = coordinator.Claim("task-1", "agent-a", TimeSpan.FromMinutes(5), Start).Lease!;
        var snapshot = coordinator.Transition("task-1", lease.LeaseId,
            WorkTaskStatus.Investigating, Start.AddSeconds(1), "inspect candidate");

        var fresh = AutonomousDevelopmentStatusProjection.Create(snapshot, Start.AddMinutes(1));
        var expired = AutonomousDevelopmentStatusProjection.Create(snapshot, Start.AddMinutes(6));

        Assert.Equal(Start.AddMinutes(1), fresh.ObservedAt);
        Assert.Equal("agent-a", fresh.AgentId);
        Assert.True(fresh.LeaseActive);
        Assert.False(expired.LeaseActive);
        Assert.Equal(2, fresh.EventSequence);
        Assert.Equal(Start.AddSeconds(1), fresh.LastTransitionAt);
        Assert.Equal("inspect candidate", fresh.LastTransitionReason);
        Assert.Equal("corr-1", fresh.CorrelationId);
        Assert.Equal(Sha, fresh.BaseSha);
    }

    [Fact]
    public void ProjectionAcceptsExpiredClaimReassignmentAsSameStateLeaseEvent()
    {
        var coordinator = CreateCoordinator();
        coordinator.Claim("task-1", "agent-a", TimeSpan.FromMinutes(1), Start);
        var reclaimed = coordinator.Claim("task-1", "agent-b", TimeSpan.FromMinutes(5), Start.AddMinutes(2));

        var projection = AutonomousDevelopmentStatusProjection.Create(reclaimed, Start.AddMinutes(3));

        Assert.Equal(WorkTaskStatus.Claimed, projection.Status);
        Assert.Equal(2, projection.EventSequence);
        Assert.Equal("agent-b", projection.AgentId);
        Assert.True(projection.LeaseActive);
    }

    [Fact]
    public void ProjectionRejectsFutureDatedEvents()
    {
        var coordinator = CreateCoordinator();
        var lease = coordinator.Claim("task-1", "agent-a", TimeSpan.FromMinutes(5), Start).Lease!;
        var snapshot = coordinator.Transition("task-1", lease.LeaseId,
            WorkTaskStatus.Investigating, Start.AddSeconds(1), "inspect candidate");
        var futureDated = snapshot with
        {
            Events = snapshot.Events.Select(item => item with
            {
                OccurredAt = item.OccurredAt.AddMinutes(1)
            }).ToArray()
        };

        Assert.Throws<ArgumentException>(() =>
            AutonomousDevelopmentStatusProjection.Create(futureDated, Start.AddSeconds(30)));
    }

    [Fact]
    public void ProjectionRejectsReplayedOrDiscontinuousEventSequence()
    {
        var coordinator = CreateCoordinator();
        var lease = coordinator.Claim("task-1", "agent-a", TimeSpan.FromMinutes(5), Start).Lease!;
        var snapshot = coordinator.Transition("task-1", lease.LeaseId,
            WorkTaskStatus.Investigating, Start.AddSeconds(1), "inspect candidate");

        var replayed = snapshot with { Events = new[] { snapshot.Events[0], snapshot.Events[0] } };
        var wrongStatus = snapshot with { Status = WorkTaskStatus.Implementing };

        Assert.Throws<ArgumentException>(() =>
            AutonomousDevelopmentStatusProjection.Create(replayed, Start.AddMinutes(1)));
        Assert.Throws<ArgumentException>(() =>
            AutonomousDevelopmentStatusProjection.Create(wrongStatus, Start.AddMinutes(1)));
    }

    [Fact]
    public void ProjectionRejectsLeaseOwnerMismatchAndPreservesCorrelationIdentity()
    {
        var coordinator = CreateCoordinator();
        var lease = coordinator.Claim("task-1", "agent-a", TimeSpan.FromMinutes(5), Start).Lease!;
        var snapshot = coordinator.Transition("task-1", lease.LeaseId,
            WorkTaskStatus.Investigating, Start.AddSeconds(1), "inspect candidate");

        var mismatchedLease = snapshot with
        {
            Lease = snapshot.Lease! with { AgentId = "agent-b" }
        };
        var mismatchedCorrelation = snapshot with
        {
            Request = snapshot.Request with { CorrelationId = "corr-other" }
        };

        Assert.Throws<ArgumentException>(() =>
            AutonomousDevelopmentStatusProjection.Create(mismatchedLease, Start.AddMinutes(1)));
        Assert.Equal("corr-other", AutonomousDevelopmentStatusProjection.Create(
            mismatchedCorrelation, Start.AddMinutes(1)).CorrelationId);
    }

    [Fact]
    public void ProjectionAcceptsLeaseFreeHostActionAndDoesNotExposeReceipt()
    {
        var now = new DateTimeOffset(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);
        var baseSha = new string('a', 40);
        var request = new WorkTaskRequest(1, "task-host", "correlation-host",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", 61,
            "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/61",
            baseSha, new[] { "src/Execution.Workflow" }, 3);
        var times = new[] { now, now.AddSeconds(1), now.AddSeconds(2), now.AddSeconds(3), now.AddSeconds(4) };
        var leaseId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var events = new[]
        {
            new WorkTaskEvent(1, WorkTaskStatus.Queued, WorkTaskStatus.Claimed, "agent-a", leaseId, times[0], "claim"),
            new WorkTaskEvent(2, WorkTaskStatus.Claimed, WorkTaskStatus.Investigating, "agent-a", leaseId, times[1], "inspect"),
            new WorkTaskEvent(3, WorkTaskStatus.Investigating, WorkTaskStatus.Implementing, "agent-a", leaseId, times[2], "implement"),
            new WorkTaskEvent(4, WorkTaskStatus.Implementing, WorkTaskStatus.Validating, "agent-a", leaseId, times[3], "validate"),
            new WorkTaskEvent(5, WorkTaskStatus.Validating, WorkTaskStatus.Blocked, "agent-a", leaseId, times[4], "awaiting human decision")
        };
        var blocked = new WorkTaskSnapshot(request, WorkTaskStatus.Blocked, null, 1, events);
        var receipt = new HostTaskActionReceipt(1, "host-receipt-1", "test-host", "human-reviewer",
            request.TaskId, request.Repository, request.CorrelationId, 5, WorkTaskStatus.Blocked,
            HostTaskAction.Stop, now.AddSeconds(10), now.AddMinutes(5), "signature");

        using var coordinator = new WorkTaskCoordinator(
            hostTaskActionReceiptVerifier: new TestHostTaskActionReceiptVerifier());
        coordinator.Restore(blocked);
        var stopped = coordinator.ResolveBlockedTask(request.TaskId, receipt,
            now.AddMinutes(1), "Human approved terminal resolution.");

        var projection = AutonomousDevelopmentStatusProjection.Create(stopped, now.AddMinutes(2));

        Assert.Equal(WorkTaskStatus.Stopped, projection.Status);
        Assert.Null(projection.AgentId);
        Assert.Null(projection.LeaseExpiresAt);
        Assert.False(projection.LeaseActive);
        Assert.Equal(6, projection.EventSequence);
        Assert.Null(projection.LatestApproval);
    }

    private sealed class TestHostTaskActionReceiptVerifier : IHostTaskActionReceiptVerifier
    {
        public bool IsTrustedIssuer(string issuer) => issuer == "test-host";
        public bool VerifySignature(string issuer, ReadOnlyMemory<byte> signingPayload, string signature) =>
            issuer == "test-host" && signature == "signature" && !signingPayload.IsEmpty;
    }
}
