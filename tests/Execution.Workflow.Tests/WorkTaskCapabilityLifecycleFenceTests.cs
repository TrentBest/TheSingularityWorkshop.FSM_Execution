using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class WorkTaskCapabilityLifecycleFenceTests
{
    [Fact]
    public void AnyLifecycleTransitionInvalidatesPriorCapabilityAndFreshGrantWorks()
    {
        var now = new DateTimeOffset(2026, 12, 9, 7, 0, 0, TimeSpan.Zero);
        var baseSha = new string('a', 40);
        var candidateSha = new string('b', 40);
        var request = new WorkTaskRequest(1, "task-lifecycle-fence", "correlation-lifecycle-fence",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", 33,
            "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/33",
            baseSha, new[] { "src/Execution.Workflow" }, 3);
        using var coordinator = new WorkTaskCoordinator();
        coordinator.Submit(request);
        var claimed = coordinator.Claim("task-lifecycle-fence", "agent-a",
            TimeSpan.FromMinutes(20), now);
        var registry = new WorkTaskCapabilityRegistry();
        var original = registry.Grant(claimed, "work/task-lifecycle-fence", candidateSha,
            new[] { "src/Execution.Workflow" },
            new[] { WorkTaskAction.ReadRepository, WorkTaskAction.WriteFiles },
            now, TimeSpan.FromMinutes(10));

        var advanced = coordinator.Transition("task-lifecycle-fence", claimed.Lease!.LeaseId,
            WorkTaskStatus.Investigating, now.AddMinutes(1), "Begin investigation.");

        var beforeRejectedDemand = coordinator.GetSnapshot("task-lifecycle-fence");
        Assert.Throws<UnauthorizedAccessException>(() => registry.Demand(original.CapabilityId,
            advanced, "work/task-lifecycle-fence", candidateSha, WorkTaskAction.WriteFiles,
            "src/Execution.Workflow/WorkTaskCoordinator.cs", now.AddMinutes(2)));
        var afterRejectedDemand = coordinator.GetSnapshot("task-lifecycle-fence");
        Assert.Equal(beforeRejectedDemand.Status, afterRejectedDemand.Status);
        Assert.Equal(beforeRejectedDemand.Attempt, afterRejectedDemand.Attempt);
        Assert.Equal(beforeRejectedDemand.Events.Count, afterRejectedDemand.Events.Count);
        Assert.Equal(beforeRejectedDemand.Events[^1], afterRejectedDemand.Events[^1]);

        var fresh = registry.Grant(advanced, "work/task-lifecycle-fence", candidateSha,
            new[] { "src/Execution.Workflow" },
            new[] { WorkTaskAction.ReadRepository, WorkTaskAction.WriteFiles },
            now.AddMinutes(1), TimeSpan.FromMinutes(10));
        registry.Demand(fresh.CapabilityId, advanced, "work/task-lifecycle-fence", candidateSha,
            WorkTaskAction.WriteFiles, "src/Execution.Workflow/WorkTaskCoordinator.cs",
            now.AddMinutes(2));
    }
}
