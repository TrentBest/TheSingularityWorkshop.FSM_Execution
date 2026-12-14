using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class HostTaskActionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);
    private static readonly Guid LeaseId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Theory]
    [InlineData(HostTaskAction.Stop, WorkTaskStatus.Stopped)]
    [InlineData(HostTaskAction.Fail, WorkTaskStatus.Failed)]
    public void HostReceiptResolvesOnlyLeaseFreeBlockedTaskAndIsAudited(HostTaskAction action, WorkTaskStatus expected)
    {
        using var coordinator = new WorkTaskCoordinator(hostTaskActionReceiptVerifier: new TrustedVerifier());
        var blocked = BlockedSnapshot();
        coordinator.Restore(blocked);
        var receipt = Receipt(blocked, action);
        var resolved = coordinator.ResolveBlockedTask("task-host", receipt, Now.AddMinutes(1), "Human approved terminal resolution.");

        Assert.Equal(expected, resolved.Status);
        Assert.Null(resolved.Lease);
        Assert.Equal(WorkTaskActorKind.Host, resolved.Events[^1].ActorKind);
        Assert.Null(resolved.Events[^1].AgentId);
        Assert.Null(resolved.Events[^1].LeaseId);
        Assert.Equal(receipt, resolved.Events[^1].HostActionReceipt);
        Assert.Equal(blocked.Events.Count + 1, resolved.Events.Count);
        Assert.Throws<UnauthorizedAccessException>(() =>
            coordinator.ResolveBlockedTask("task-host", receipt, Now.AddMinutes(1), "replay"));
    }

    [Fact]
    public void HostResolutionRejectsMissingVerifierAndReceiptScopeMismatchWithoutMutation()
    {
        using var coordinator = new WorkTaskCoordinator();
        var blocked = BlockedSnapshot();
        coordinator.Restore(blocked);
        var before = coordinator.GetSnapshot("task-host");
        Assert.Throws<UnauthorizedAccessException>(() =>
            coordinator.ResolveBlockedTask("task-host", Receipt(blocked, HostTaskAction.Stop),
                Now.AddMinutes(1), "unauthorized"));
        Assert.Equal(before, coordinator.GetSnapshot("task-host"));

        using var trusted = new WorkTaskCoordinator(hostTaskActionReceiptVerifier: new TrustedVerifier());
        trusted.Restore(blocked);
        var wrongTask = Receipt(blocked, HostTaskAction.Stop) with { TaskId = "other-task" };
        Assert.Throws<UnauthorizedAccessException>(() =>
            trusted.ResolveBlockedTask("task-host", wrongTask, Now.AddMinutes(1), "wrong task"));
        Assert.Equal(before, trusted.GetSnapshot("task-host"));
    }

    [Fact]
    public void HostReceiptSignatureAndExpiryAreEnforced()
    {
        using var coordinator = new WorkTaskCoordinator(hostTaskActionReceiptVerifier: new TrustedVerifier(validSignature: false));
        var blocked = BlockedSnapshot();
        coordinator.Restore(blocked);
        Assert.Throws<UnauthorizedAccessException>(() =>
            coordinator.ResolveBlockedTask("task-host", Receipt(blocked, HostTaskAction.Fail),
                Now.AddMinutes(1), "bad signature"));

        using var expired = new WorkTaskCoordinator(hostTaskActionReceiptVerifier: new TrustedVerifier());
        expired.Restore(blocked);
        var receipt = Receipt(blocked, HostTaskAction.Fail) with
        {
            IssuedAt = Now.AddMinutes(-20),
            ExpiresAt = Now.AddMinutes(-10)
        };
        Assert.Throws<UnauthorizedAccessException>(() =>
            expired.ResolveBlockedTask("task-host", receipt, Now.AddMinutes(1), "expired"));
    }

    [Fact]
    public void RestoredHostEventRequiresTrustedSignatureAndReceiptIdsCannotBeReused()
    {
        var blocked = BlockedSnapshot();
        using var coordinator = new WorkTaskCoordinator(hostTaskActionReceiptVerifier: new TrustedVerifier());
        coordinator.Restore(blocked);
        var resolved = coordinator.ResolveBlockedTask("task-host", Receipt(blocked, HostTaskAction.Stop),
            Now.AddMinutes(1), "approved stop");
        using var restored = new WorkTaskCoordinator(hostTaskActionReceiptVerifier: new TrustedVerifier(validSignature: false));
        Assert.Throws<UnauthorizedAccessException>(() => restored.Restore(resolved));
    }

    [Fact]
    public void PersistentHostResolutionIsJournaledAndRestoredWithReceiptVerification()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-host-{Guid.NewGuid():N}.jsonl");
        try
        {
            var blocked = BlockedSnapshot();
            var queued = blocked with
            {
                Status = WorkTaskStatus.Queued,
                Lease = null,
                Attempt = 0,
                Events = Array.Empty<WorkTaskEvent>()
            };
            SeedJournal(path, blocked);

            var receipt = Receipt(blocked, HostTaskAction.Stop);
            using (var coordinator = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(path), hostTaskActionReceiptVerifier: new TrustedVerifier()))
            {
                var stopped = coordinator.ResolveBlockedTask("task-host", receipt,
                    Now.AddMinutes(1), "Human approved stop.");
                Assert.Equal(WorkTaskStatus.Stopped, stopped.Status);
                Assert.Equal(WorkTaskActorKind.Host, stopped.Events[^1].ActorKind);
            }

            using var restarted = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(path), hostTaskActionReceiptVerifier: new TrustedVerifier());
            var recovered = restarted.GetSnapshot("task-host");
            Assert.Equal(WorkTaskStatus.Stopped, recovered.Status);
            Assert.Equal(receipt.ReceiptId, recovered.Events[^1].HostActionReceipt!.ReceiptId);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void PersistentHostResolutionFailsClosedWhenAppendFails()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-host-failure-{Guid.NewGuid():N}.jsonl");
        try
        {
            var blocked = BlockedSnapshot();
            var queued = blocked with
            {
                Status = WorkTaskStatus.Queued,
                Lease = null,
                Attempt = 0,
                Events = Array.Empty<WorkTaskEvent>()
            };
            SeedJournal(path, blocked);
            var store = new JsonlWorkTaskStore(path);
            File.Delete(path);
            Directory.CreateDirectory(path);

            using var coordinator = new PersistentWorkTaskCoordinator(
                store, hostTaskActionReceiptVerifier: new TrustedVerifier());
            Assert.Throws<InvalidOperationException>(() => coordinator.ResolveBlockedTask(
                "task-host", Receipt(blocked, HostTaskAction.Fail),
                Now.AddMinutes(1), "Human approved failure."));
            Assert.Throws<InvalidOperationException>(() => coordinator.GetSnapshot("task-host"));
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path);
            else if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void SeedJournal(string path, WorkTaskSnapshot blocked)
    {
        var queued = blocked with
        {
            Status = WorkTaskStatus.Queued,
            Lease = null,
            Attempt = 0,
            Events = Array.Empty<WorkTaskEvent>()
        };
        using var seed = new JsonlWorkTaskStore(path);
        seed.Create(queued);
        for (var count = 1; count <= blocked.Events.Count; count++)
        {
            var events = blocked.Events.Take(count).ToArray();
            var status = events[^1].Current;
            var lease = status == WorkTaskStatus.Blocked
                ? null
                : new WorkTaskLease("agent-a", LeaseId, Now.AddHours(1));
            seed.Append(blocked with
            {
                Status = status,
                Lease = lease,
                Attempt = events.Count(item => item.Current == WorkTaskStatus.Validating),
                Events = events
            });
        }
    }

    private static WorkTaskSnapshot BlockedSnapshot()
    {
        var request = new WorkTaskRequest(1, "task-host", "correlation-host",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", 61,
            "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/61",
            new string('a', 40), new[] { "src/Execution.Workflow" }, 3);
        var times = new[] { Now, Now.AddSeconds(1), Now.AddSeconds(2), Now.AddSeconds(3), Now.AddSeconds(4) };
        var events = new[]
        {
            new WorkTaskEvent(1, WorkTaskStatus.Queued, WorkTaskStatus.Claimed, "agent-a", LeaseId, times[0], "claim"),
            new WorkTaskEvent(2, WorkTaskStatus.Claimed, WorkTaskStatus.Investigating, "agent-a", LeaseId, times[1], "inspect"),
            new WorkTaskEvent(3, WorkTaskStatus.Investigating, WorkTaskStatus.Implementing, "agent-a", LeaseId, times[2], "implement"),
            new WorkTaskEvent(4, WorkTaskStatus.Implementing, WorkTaskStatus.Validating, "agent-a", LeaseId, times[3], "validate"),
            new WorkTaskEvent(5, WorkTaskStatus.Validating, WorkTaskStatus.Blocked, "agent-a", LeaseId, times[4],
                "host-action-test: awaiting human decision")
        };
        return new WorkTaskSnapshot(request, WorkTaskStatus.Blocked, null, 1, events);
    }

    private static HostTaskActionReceipt Receipt(WorkTaskSnapshot snapshot, HostTaskAction action) =>
        new(1, "receipt-"+Guid.NewGuid().ToString("N"), "test-host", "human-reviewer",
            snapshot.Request.TaskId, snapshot.Request.Repository, snapshot.Request.CorrelationId,
            snapshot.Events.Count, WorkTaskStatus.Blocked, action, Now.AddSeconds(10),
            Now.AddMinutes(5), "signature");

    private sealed class TrustedVerifier(bool validSignature = true) : IHostTaskActionReceiptVerifier
    {
        public bool IsTrustedIssuer(string issuer) => issuer == "test-host";
        public bool VerifySignature(string issuer, ReadOnlyMemory<byte> signingPayload, string signature) =>
            validSignature && issuer == "test-host" && signature == "signature" && signingPayload.Length > 0;
    }
}
