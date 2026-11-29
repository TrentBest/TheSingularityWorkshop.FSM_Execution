using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CiAiCapabilityGateReevaluationCoordinatorTests
{
    private static readonly DateTimeOffset Created =
        new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset BoundAt = Created.AddMinutes(1);
    private static readonly DateTimeOffset ObservedAt = Created.AddMinutes(2);
    private static readonly DateTimeOffset Now = Created.AddMinutes(3);

    private static CiAiRequestTaskMapping Mapping() =>
        new(1, "request-1", "operation-1", "idempotency-1", "task-1", "correlation-1",
            "TrentBest/TheSingularityWorkshop.Execution", "refs/heads/work/task-1",
            new string('a', 40), ".github/workflows/build.yml", "refs/heads/development",
            new string('b', 40), "build", "Resolve candidate", "Verify candidate",
            "ciai-production", "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", Created, Created.AddHours(2));

    private static CiAiDispatchRunBinding Binding() =>
        new(12345, 1, "TrentBest/TheSingularityWorkshop.Execution",
            ".github/workflows/build.yml", "refs/heads/development", new string('b', 40),
            "refs/heads/work/task-1", new string('a', 40), "workflow_dispatch", BoundAt);

    private static CiAiCapabilityGateObservation Observation(
        CiAiCapabilityGateState state = CiAiCapabilityGateState.Waiting,
        string digest = null!,
        DateTimeOffset? observedAt = null) =>
        new(1, "request-1", "operation-1", "TrentBest/TheSingularityWorkshop.Execution",
            "physics.kinematics.prescribed-motion.v1", 12345, 1, new string('a', 40),
            state, digest ?? new string('c', 64), state == CiAiCapabilityGateState.Waiting ? "evidence-pending" : null,
            observedAt ?? ObservedAt);

    private static (JsonlCiAiRequestTaskMappingJournal Requests, JsonlCiAiCapabilityGateObservationJournal Observations,
        string RequestPath, string ObservationPath) Journals(bool bind = true)
    {
        var requestPath = Path.Combine(Path.GetTempPath(), $"execution-ciai-request-{Guid.NewGuid():N}.jsonl");
        var observationPath = Path.Combine(Path.GetTempPath(), $"execution-ciai-observation-{Guid.NewGuid():N}.jsonl");
        var requests = new JsonlCiAiRequestTaskMappingJournal(requestPath);
        requests.CreateDispatchIntent(Mapping());
        if (bind)
            requests.BindRun("request-1", Binding(), Now);
        return (requests, new JsonlCiAiCapabilityGateObservationJournal(observationPath), requestPath, observationPath);
    }

    private sealed class FixedObserver(CiAiCapabilityGateObservation observation) : ICiAiCapabilityGateObserver
    {
        public int Calls { get; private set; }

        public Task<CiAiCapabilityGateObservation> ObserveAsync(
            CiAiRequestTaskMapping mapping, CiAiDispatchRunBinding binding,
            string gateId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(observation);
        }
    }

    private sealed class RecordingSink : ICiAiGateReevaluationSink
    {
        public List<CiAiGateReevaluationEvent> Events { get; } = [];

        public Task ReevaluateAsync(CiAiGateReevaluationEvent reevaluation, CancellationToken cancellationToken)
        {
            Events.Add(reevaluation);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task PersistsExactVerifiedObservationBeforeCompositeReevaluation()
    {
        var files = Journals();
        try
        {
            var observer = new FixedObserver(Observation());
            var sink = new RecordingSink();

            var result = await CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
                files.Requests, files.Observations, observer, sink, "request-1",
                "physics.kinematics.prescribed-motion.v1", Now);

            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.RecordedAndReevaluated, result.Outcome);
            Assert.Equal(Observation(), files.Observations.Get("request-1", "physics.kinematics.prescribed-motion.v1"));
            var reevaluation = Assert.Single(sink.Events);
            Assert.Equal("task-1", reevaluation.TaskId);
            Assert.Equal("correlation-1", reevaluation.CorrelationId);
            Assert.Equal(CiAiCapabilityGateState.Waiting, reevaluation.State);
            Assert.Equal(64, reevaluation.TransitionId.Length);
        }
        finally
        {
            if (File.Exists(files.RequestPath)) File.Delete(files.RequestPath);
            if (File.Exists(files.ObservationPath)) File.Delete(files.ObservationPath);
        }
    }

    [Fact]
    public async Task ExactReplayReemitsSameIdempotentTransitionForCrashRecovery()
    {
        var files = Journals();
        try
        {
            var observer = new FixedObserver(Observation());
            var sink = new RecordingSink();

            var first = await CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
                files.Requests, files.Observations, observer, sink, "request-1",
                "physics.kinematics.prescribed-motion.v1", Now);
            var replay = await CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
                files.Requests, files.Observations, observer, sink, "request-1",
                "physics.kinematics.prescribed-motion.v1", Now);

            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.RecordedAndReevaluated, first.Outcome);
            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.DuplicateReevaluated, replay.Outcome);
            Assert.Equal(2, sink.Events.Count);
            Assert.Equal(sink.Events[0].TransitionId, sink.Events[1].TransitionId);
        }
        finally
        {
            if (File.Exists(files.RequestPath)) File.Delete(files.RequestPath);
            if (File.Exists(files.ObservationPath)) File.Delete(files.ObservationPath);
        }
    }

    [Fact]
    public async Task MismatchedCandidateShaCannotReachJournalOrSink()
    {
        var files = Journals();
        try
        {
            var invalid = Observation() with { CandidateSha = new string('d', 40) };
            var sink = new RecordingSink();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
                    files.Requests, files.Observations, new FixedObserver(invalid), sink,
                    "request-1", "physics.kinematics.prescribed-motion.v1", Now));

            Assert.Null(files.Observations.Get("request-1", "physics.kinematics.prescribed-motion.v1"));
            Assert.Empty(sink.Events);
        }
        finally
        {
            if (File.Exists(files.RequestPath)) File.Delete(files.RequestPath);
            if (File.Exists(files.ObservationPath)) File.Delete(files.ObservationPath);
        }
    }

    [Fact]
    public async Task UnboundRequestCannotBeObservedOrReevaluated()
    {
        var files = Journals(bind: false);
        try
        {
            var observer = new FixedObserver(Observation());
            var sink = new RecordingSink();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
                    files.Requests, files.Observations, observer, sink,
                    "request-1", "physics.kinematics.prescribed-motion.v1", Now));

            Assert.Equal(0, observer.Calls);
            Assert.Empty(sink.Events);
        }
        finally
        {
            if (File.Exists(files.RequestPath)) File.Delete(files.RequestPath);
            if (File.Exists(files.ObservationPath)) File.Delete(files.ObservationPath);
        }
    }

    [Fact]
    public async Task WaitingMayAdvanceToSatisfiedButTerminalVerdictCannotChange()
    {
        var files = Journals();
        try
        {
            var waiting = Observation();
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Appended, files.Observations.Record(waiting));

            var satisfied = Observation(CiAiCapabilityGateState.Satisfied, new string('d', 64),
                ObservedAt.AddMinutes(1));
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Appended, files.Observations.Record(satisfied));

            var contradictory = Observation(CiAiCapabilityGateState.Blocked, new string('e', 64),
                ObservedAt.AddMinutes(2));
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Conflict, files.Observations.Record(contradictory));
            Assert.Equal(satisfied, files.Observations.Get("request-1", "physics.kinematics.prescribed-motion.v1"));
        }
        finally
        {
            if (File.Exists(files.RequestPath)) File.Delete(files.RequestPath);
            if (File.Exists(files.ObservationPath)) File.Delete(files.ObservationPath);
        }
    }
}
