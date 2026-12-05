using System.Net;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class ExecutionCiAiWorkflowDispatchAuthorizationGateTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 17, 0, 0, TimeSpan.Zero);
    private const string Digest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static CiAiRequestTaskMapping Mapping() =>
        new(CiAiRequestTaskMapping.CurrentSchemaVersion,
            "request-auth-1", "operation-auth-1", "idempotency-auth-1",
            "task-auth-1", "correlation-auth-1", "TrentBest/Example",
            "refs/heads/feature/adp-candidate", new string('c', 40),
            ".github/workflows/validate-candidate.yml", "refs/heads/development",
            new string('a', 40), "Validate candidate", "Resolve candidate",
            "Verify candidate checkout", "github-actions", "https://artifacts.example.test",
            "https://host.example.test/api/v1/receipts", "github-app-approval",
            Now.AddHours(-1), Now.AddHours(1), new string('b', 40))
        {
            JobKey = "candidate-validation",
            SourceArtifactName = "ciai-test-results-1"
        };

    private static (CiWorkflowDispatchAuthorizationSubject Subject,
        CiWorkflowDispatchHostObservation Observation,
        CiWorkflowDispatchAuthorization Authorization) CreateAuthorization(CiAiRequestTaskMapping mapping)
    {
        var subject = new CiWorkflowDispatchAuthorizationSubject(
            mapping.RequestId, Digest, mapping.Repository, mapping.WorkflowPath,
            mapping.TrustedWorkflowRef, mapping.TrustedWorkflowSha,
            mapping.CandidateRef, mapping.CandidateSha, 123456, 1, 3,
            Now.AddHours(-1), Now.AddHours(1));
        var observation = new CiWorkflowDispatchHostObservation(
            mapping.Repository, mapping.WorkflowPath, mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha, mapping.CandidateRef, mapping.CandidateSha,
            123456, 1, true, Now.AddSeconds(-2));
        var authorization = new CiWorkflowDispatchAuthorization(
            CiWorkflowDispatchAuthorizationEvaluator.ExpectedAuthorizationSchema,
            "authorization-once-1", "execution-host", mapping.RequestId, Digest,
            mapping.Repository, mapping.WorkflowPath, mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha, mapping.CandidateRef, mapping.CandidateSha,
            123456, 1, 1, Now.AddSeconds(-1), Now.AddMinutes(5),
            observation.ComputeDigest());
        return (subject, observation, authorization);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ContextProvider(ExecutionCiAiDispatchAuthorizationContext context)
        : IExecutionCiAiDispatchAuthorizationContextProvider
    {
        public ValueTask<ExecutionCiAiDispatchAuthorizationContext> GetAsync(
            CiAiRequestTaskMapping mapping, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(context);
        }
    }

    private sealed class ObservationProvider(CiWorkflowDispatchHostObservation observation)
        : IExecutionCiAiDispatchHostObservationProvider
    {
        public int Calls { get; private set; }
        public ValueTask<CiWorkflowDispatchHostObservation> ObserveAsync(
            CiWorkflowDispatchAuthorizationSubject subject, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return ValueTask.FromResult(observation);
        }
    }

    [Fact]
    public async Task ConsumesAuthorizationOnceAndPersistsReplayAcrossHostRestart()
    {
        var mapping = Mapping();
        var (subject, observation, authorization) = CreateAuthorization(mapping);
        var context = new ExecutionCiAiDispatchAuthorizationContext(
            subject, authorization, "execution-host",
            new HashSet<string>(StringComparer.Ordinal) { "execution-host" });
        var path = Path.Combine(Path.GetTempPath(), $"ciai-dispatch-auth-{Guid.NewGuid():N}.jsonl");
        try
        {
            var ledger = new FileExecutionCiAiDispatchAuthorizationReplayLedger(path);
            var observations = new ObservationProvider(observation);
            var gate = new ExecutionCiAiWorkflowDispatchAuthorizationGate(
                new ContextProvider(context), observations, ledger, new FixedTimeProvider(Now));

            await gate.AuthorizeAndConsumeAsync(mapping, CancellationToken.None);

            Assert.Contains(authorization.AuthorizationId, ledger.ReadConsumedAuthorizationIds());
            Assert.Equal(1, observations.Calls);

            var restartedLedger = new FileExecutionCiAiDispatchAuthorizationReplayLedger(path);
            var restartedGate = new ExecutionCiAiWorkflowDispatchAuthorizationGate(
                new ContextProvider(context), observations, restartedLedger, new FixedTimeProvider(Now));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                restartedGate.AuthorizeAndConsumeAsync(mapping, CancellationToken.None));
            Assert.Equal(2, observations.Calls);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".lock")) File.Delete(path + ".lock");
        }
    }

    [Fact]
    public async Task RejectsMappingThatDoesNotMatchTheAuthorizedCandidateBeforeProviderObservation()
    {
        var mapping = Mapping();
        var (subject, observation, authorization) = CreateAuthorization(mapping);
        var context = new ExecutionCiAiDispatchAuthorizationContext(
            subject, authorization, "execution-host",
            new HashSet<string>(StringComparer.Ordinal) { "execution-host" });
        var observations = new ObservationProvider(observation);
        var path = Path.Combine(Path.GetTempPath(), $"ciai-dispatch-auth-{Guid.NewGuid():N}.jsonl");
        try
        {
            var gate = new ExecutionCiAiWorkflowDispatchAuthorizationGate(
                new ContextProvider(context), observations,
                new FileExecutionCiAiDispatchAuthorizationReplayLedger(path), new FixedTimeProvider(Now));
            var wrongCandidate = mapping with { CandidateSha = new string('d', 40) };

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                gate.AuthorizeAndConsumeAsync(wrongCandidate, CancellationToken.None));

            Assert.Equal(0, observations.Calls);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".lock")) File.Delete(path + ".lock");
        }
    }

    [Fact]
    public async Task RejectsStaleProviderObservationWithoutConsumingAuthorization()
    {
        var mapping = Mapping();
        var (subject, observation, authorization) = CreateAuthorization(mapping);
        var stale = observation with { ObservedAtUtc = Now.AddMinutes(-2) };
        var context = new ExecutionCiAiDispatchAuthorizationContext(
            subject, authorization, "execution-host",
            new HashSet<string>(StringComparer.Ordinal) { "execution-host" });
        var path = Path.Combine(Path.GetTempPath(), $"ciai-dispatch-auth-{Guid.NewGuid():N}.jsonl");
        try
        {
            var ledger = new FileExecutionCiAiDispatchAuthorizationReplayLedger(path);
            var gate = new ExecutionCiAiWorkflowDispatchAuthorizationGate(
                new ContextProvider(context), new ObservationProvider(stale), ledger, new FixedTimeProvider(Now));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                gate.AuthorizeAndConsumeAsync(mapping, CancellationToken.None));

            Assert.Empty(ledger.ReadConsumedAuthorizationIds());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".lock")) File.Delete(path + ".lock");
        }
    }

    [Fact]
    public void RejectsTruncatedLedgerHistoryAfterRestart()
    {
        var mapping = Mapping();
        var (_, _, authorization) = CreateAuthorization(mapping);
        var path = Path.Combine(Path.GetTempPath(), $"ciai-dispatch-auth-{Guid.NewGuid():N}.jsonl");
        try
        {
            var ledger = new FileExecutionCiAiDispatchAuthorizationReplayLedger(path);
            Assert.True(ledger.TryConsume(authorization, Now));
            File.AppendAllText(path, "{");
            var restarted = new FileExecutionCiAiDispatchAuthorizationReplayLedger(path);

            Assert.Throws<InvalidDataException>(() => restarted.ReadConsumedAuthorizationIds());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".lock")) File.Delete(path + ".lock");
        }
    }
}
