using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CiAiCapabilityGateReevaluationCoordinatorTests
{
    private static readonly DateTimeOffset Created = new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset BoundAt = Created.AddMinutes(1);
    private static readonly DateTimeOffset ObservedAt = Created.AddMinutes(2);
    private static readonly DateTimeOffset Now = Created.AddMinutes(3);
    private const string GateId = "physics.kinematics.prescribed-motion.v1";
    private const string ProviderRepository = "TrentBest/TheSingularityWorkshop.Physics";
    private const string CapabilityVersion = "0.1.0-alpha.1";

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

    private static CiAiCapabilityGatePolicyRegistry Policies() =>
        new([new CiAiCapabilityGatePolicy(GateId, ProviderRepository, CapabilityVersion, true)]);

    private static CiAiCapabilityGateObservation Observation(
        CiAiCapabilityGateState state = CiAiCapabilityGateState.Waiting,
        string digest = null!,
        DateTimeOffset? observedAt = null,
        bool protectedPush = false) =>
        new(1, "request-1", "operation-1", "TrentBest/TheSingularityWorkshop.Execution",
            GateId, 12345, 1, new string('a', 40),
            ProviderRepository, new string('f', 40), 67890, 1, CapabilityVersion,
            protectedPush, state, digest ?? new string('c', 64),
            state == CiAiCapabilityGateState.Waiting ? "evidence-pending" : null,
            observedAt ?? ObservedAt);

    private static (JsonlCiAiRequestTaskMappingJournal Requests,
        JsonlCiAiCapabilityGateObservationJournal Observations,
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
            CiAiRequestTaskMapping mapping, CiAiDispatchRunBinding binding, string gateId,
            string providerRepository, string capabilityVersion, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(observation);
        }
    }

    private sealed class CancellingObserver(
        JsonlCiAiRequestTaskMappingJournal requests,
        CiAiCapabilityGateObservation observation) : ICiAiCapabilityGateObserver
    {
        public Task<CiAiCapabilityGateObservation> ObserveAsync(
            CiAiRequestTaskMapping mapping, CiAiDispatchRunBinding binding, string gateId,
            string providerRepository, string capabilityVersion, CancellationToken cancellationToken)
        {
            requests.Cancel(mapping.RequestId);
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

    private sealed class FailOnceSink : ICiAiGateReevaluationSink
    {
        public CiAiGateReevaluationEvent? Event { get; private set; }

        public Task ReevaluateAsync(CiAiGateReevaluationEvent reevaluation, CancellationToken cancellationToken)
        {
            Event = reevaluation;
            return Task.FromException(new InvalidOperationException("Simulated sink outage after durable append."));
        }
    }

    private static Task<CiAiCapabilityGateReevaluationResult> ObserveAsync(
        (JsonlCiAiRequestTaskMappingJournal Requests,
            JsonlCiAiCapabilityGateObservationJournal Observations,
            string RequestPath, string ObservationPath) files,
        FixedObserver observer,
        ICiAiGateReevaluationSink sink) =>
        CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
            files.Requests, files.Observations, observer, sink, "request-1", GateId,
            Policies(), Now);

    [Fact]
    public void HostPolicyRegistryRejectsDuplicateAndUnknownCapabilityGates()
    {
        var policy = new CiAiCapabilityGatePolicy(GateId, ProviderRepository, CapabilityVersion, true);
        Assert.Throws<ArgumentException>(() =>
            new CiAiCapabilityGatePolicyRegistry(new[] { policy, policy }));
        Assert.Throws<KeyNotFoundException>(() => Policies().Resolve("unregistered.capability.v1"));
    }

    [Fact]
    public async Task PersistsProviderEvidenceBoundToDistinctConsumerRunBeforeReevaluation()
    {
        var files = Journals();
        try
        {
            var observer = new FixedObserver(Observation());
            var sink = new RecordingSink();

            var result = await ObserveAsync(files, observer, sink);

            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.RecordedAndReevaluated, result.Outcome);
            Assert.Equal(Observation(), files.Observations.Get("request-1", GateId));
            var reevaluation = Assert.Single(sink.Events);
            Assert.Equal("task-1", reevaluation.TaskId);
            Assert.Equal("correlation-1", reevaluation.CorrelationId);
            Assert.Equal("TrentBest/TheSingularityWorkshop.Execution", reevaluation.ConsumerRepository);
            Assert.Equal(new string('a', 40), reevaluation.CandidateSha);
            Assert.Equal(12345, reevaluation.ConsumerRunId);
            Assert.Equal(ProviderRepository, reevaluation.ProviderRepository);
            Assert.Equal(new string('f', 40), reevaluation.ProviderSourceSha);
            Assert.Equal(67890, reevaluation.ProviderRunId);
            Assert.Equal(CiAiCapabilityGateState.Waiting, reevaluation.State);
            Assert.Equal(64, reevaluation.TransitionId.Length);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task ExactReplayReemitsSameIdempotentTransitionForCrashRecovery()
    {
        var files = Journals();
        try
        {
            var observer = new FixedObserver(Observation());
            var sink = new RecordingSink();

            var first = await ObserveAsync(files, observer, sink);
            var replay = await ObserveAsync(files, observer, sink);

            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.RecordedAndReevaluated, first.Outcome);
            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.DuplicateReevaluated, replay.Outcome);
            Assert.Equal(2, sink.Events.Count);
            Assert.Equal(sink.Events[0].TransitionId, sink.Events[1].TransitionId);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task MismatchedConsumerCandidateCannotReachJournalOrSink()
    {
        var files = Journals();
        try
        {
            var invalid = Observation() with { CandidateSha = new string('d', 40) };
            var observer = new FixedObserver(invalid);
            var sink = new RecordingSink();

            await Assert.ThrowsAsync<InvalidOperationException>(() => ObserveAsync(files, observer, sink));

            Assert.Null(files.Observations.Get("request-1", GateId));
            Assert.Empty(sink.Events);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task ProviderIdentityAndVersionMustMatchRegisteredGatePolicy()
    {
        var files = Journals();
        try
        {
            var invalid = Observation() with { ProviderRepository = "TrentBest/UntrustedRepo" };
            var observer = new FixedObserver(invalid);
            var sink = new RecordingSink();

            await Assert.ThrowsAsync<InvalidOperationException>(() => ObserveAsync(files, observer, sink));

            Assert.Null(files.Observations.Get("request-1", GateId));
            Assert.Empty(sink.Events);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task CandidateOnlyPhysicsEvidenceRemainsWaitingForProtectedDependencyGate()
    {
        var files = Journals();
        try
        {
            var candidateSatisfied = Observation(CiAiCapabilityGateState.Satisfied,
                new string('d', 64), protectedPush: false);
            var observer = new FixedObserver(candidateSatisfied);
            var sink = new RecordingSink();

            var result = await ObserveAsync(files, observer, sink);

            Assert.Equal(CiAiCapabilityGateState.Waiting, result.Observation.State);
            Assert.Equal("devcap.protected-push-evidence-required", result.Observation.ReasonCode);
            Assert.Equal(CiAiCapabilityGateState.Waiting, Assert.Single(sink.Events).State);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task WaitingCanAdvanceWhenAProtectedProviderRunReplacesTheCandidateRun()
    {
        var files = Journals();
        try
        {
            var sink = new RecordingSink();
            var candidateObservation = Observation();
            var candidateResult = await ObserveAsync(
                files, new FixedObserver(candidateObservation), sink);

            var protectedObservation = Observation(
                CiAiCapabilityGateState.Satisfied, new string('d', 64),
                ObservedAt.AddMinutes(1), protectedPush: true) with
            {
                ProviderSourceSha = new string('e', 40),
                ProviderRunId = 67891
            };
            var protectedResult = await CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
                files.Requests, files.Observations, new FixedObserver(protectedObservation), sink,
                "request-1", GateId, Policies(), Now.AddMinutes(1));

            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.RecordedAndReevaluated, candidateResult.Outcome);
            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.RecordedAndReevaluated, protectedResult.Outcome);
            Assert.Equal(CiAiCapabilityGateState.Satisfied, protectedResult.Observation.State);
            Assert.Equal(67891, Assert.Single(sink.Events.Where(item => item.State == CiAiCapabilityGateState.Satisfied)).ProviderRunId);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task UnboundRequestCannotBeObservedOrReevaluated()
    {
        var files = Journals(bind: false);
        try
        {
            var observer = new FixedObserver(Observation());
            var sink = new RecordingSink();

            await Assert.ThrowsAsync<InvalidOperationException>(() => ObserveAsync(files, observer, sink));

            Assert.Equal(0, observer.Calls);
            Assert.Empty(sink.Events);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task DifferentWaitingReasonProducesDistinctReevaluationTransition()
    {
        var files = Journals();
        try
        {
            var sink = new RecordingSink();
            var first = Observation();
            var second = first with { ReasonCode = "provider-run-not-yet-protected" };

            await ObserveAsync(files, new FixedObserver(first), sink);
            await ObserveAsync(files, new FixedObserver(second), sink);

            Assert.Equal(2, sink.Events.Count);
            Assert.NotEqual(sink.Events[0].TransitionId, sink.Events[1].TransitionId);
            Assert.Equal("evidence-pending", sink.Events[0].ReasonCode);
            Assert.Equal("provider-run-not-yet-protected", sink.Events[1].ReasonCode);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task CancellationDuringProviderObservationCannotReachJournalOrSink()
    {
        var files = Journals();
        try
        {
            var observer = new CancellingObserver(files.Requests, Observation());
            var sink = new RecordingSink();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CiAiCapabilityGateReevaluationCoordinator.ObserveAsync(
                    files.Requests, files.Observations, observer, sink,
                    "request-1", GateId, Policies(), Now));

            Assert.True(files.Requests.Get("request-1").Cancelled);
            Assert.Null(files.Observations.Get("request-1", GateId));
            Assert.Empty(sink.Events);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public void ObservationJournalReplaysDurableStateAcrossProcessRestart()
    {
        var files = Journals();
        try
        {
            var waiting = Observation();
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Appended, files.Observations.Record(waiting));

            var reopened = new JsonlCiAiCapabilityGateObservationJournal(files.ObservationPath);
            Assert.Equal(waiting, reopened.Get("request-1", GateId));

            var satisfied = Observation(CiAiCapabilityGateState.Satisfied,
                new string('d', 64), ObservedAt.AddMinutes(1), protectedPush: true);
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Appended, reopened.Record(satisfied));

            var reopenedAgain = new JsonlCiAiCapabilityGateObservationJournal(files.ObservationPath);
            Assert.Equal(satisfied, reopenedAgain.Get("request-1", GateId));
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Conflict,
                reopenedAgain.Record(Observation(CiAiCapabilityGateState.Blocked,
                    new string('e', 64), ObservedAt.AddMinutes(2), protectedPush: true)));
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public async Task SinkFailureAfterDurableAppendCanBeRecoveredByExactReplay()
    {
        var files = Journals();
        try
        {
            var observer = new FixedObserver(Observation());
            var failingSink = new FailOnceSink();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ObserveAsync(files, observer, failingSink));
            Assert.Equal(Observation(), files.Observations.Get("request-1", GateId));

            var recoverySink = new RecordingSink();
            var replay = await ObserveAsync(files, observer, recoverySink);

            Assert.Equal(CiAiCapabilityGateReevaluationOutcome.DuplicateReevaluated, replay.Outcome);
            Assert.Single(recoverySink.Events);
            Assert.Equal(failingSink.Event!.TransitionId, recoverySink.Events[0].TransitionId);
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    [Fact]
    public void WaitingMayAdvanceToProtectedSatisfiedButTerminalVerdictCannotChange()
    {
        var files = Journals();
        try
        {
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Appended,
                files.Observations.Record(Observation()));

            var satisfied = Observation(CiAiCapabilityGateState.Satisfied,
                new string('d', 64), ObservedAt.AddMinutes(1), protectedPush: true);
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Appended, files.Observations.Record(satisfied));

            var contradictory = Observation(CiAiCapabilityGateState.Blocked,
                new string('e', 64), ObservedAt.AddMinutes(2), protectedPush: true) with
            {
                ProviderSourceSha = new string('e', 40),
                ProviderRunId = 67891
            };
            Assert.Equal(CiAiCapabilityGateJournalOutcome.Conflict, files.Observations.Record(contradictory));
            Assert.Equal(satisfied, files.Observations.Get("request-1", GateId));
        }
        finally { Cleanup(files.RequestPath, files.ObservationPath); }
    }

    private static void Cleanup(string requestPath, string observationPath)
    {
        if (File.Exists(requestPath)) File.Delete(requestPath);
        if (File.Exists(observationPath)) File.Delete(observationPath);
    }
}
