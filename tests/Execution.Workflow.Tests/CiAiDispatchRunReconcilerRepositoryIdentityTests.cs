using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class CiAiDispatchRunReconcilerRepositoryIdentityTests
{
    [Fact]
    public void RepeatedObservationWithRepositoryAndShaCasingDifferencesIsNotAmbiguous()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-reconcile-case-{Guid.NewGuid():N}.jsonl");
        try
        {
            var created = new DateTimeOffset(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);
            var mapping = new CiAiRequestTaskMapping(
                1, "request-case", "operation-case", "idempotency-case", "task-case", "correlation-case",
                "TrentBest/TheSingularityWorkshop.Execution", "refs/heads/work/task-case",
                new string('a', 40), ".github/workflows/build.yml", "refs/heads/development",
                new string('b', 40), "build", "Resolve candidate", "Verify candidate",
                "ciai-production", "https://artifacts.example.test/",
                "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
                "ciai-ack-profile", created, created.AddHours(2));
            var journal = new JsonlCiAiRequestTaskMappingJournal(path);
            Assert.Equal(CiAiRequestMappingAppendOutcome.Appended, journal.CreateDispatchIntent(mapping));

            var binding = new CiAiDispatchRunBinding(
                12345, 1, mapping.Repository, mapping.WorkflowPath, mapping.TrustedWorkflowRef,
                mapping.TrustedWorkflowSha, mapping.CandidateRef, mapping.CandidateSha,
                "workflow_dispatch", created.AddMinutes(1));
            var marker = CiAiDispatchRunMarker.Parse(System.Text.Encoding.UTF8.GetBytes(
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    contract = CiAiDispatchRunMarker.Contract,
                    requestId = mapping.RequestId,
                    operationId = mapping.OperationId,
                    idempotencyKey = mapping.IdempotencyKey,
                    runId = 12345,
                    runAttempt = 1
                })));
            var variant = binding with
            {
                Repository = "trentbest/thesingularityworkshop.execution",
                WorkflowSha = mapping.TrustedWorkflowSha.ToUpperInvariant(),
                CandidateSha = mapping.CandidateSha.ToUpperInvariant(),
                BoundAt = created.AddMinutes(2)
            };

            var result = CiAiDispatchRunReconciler.Reconcile(
                journal,
                mapping.RequestId,
                new[] { new CiAiDispatchRunObservation(binding, marker), new CiAiDispatchRunObservation(variant, marker) },
                created.AddMinutes(3));

            Assert.Equal(CiAiDispatchReconciliationOutcome.Bound, result.Outcome);
            Assert.Equal(created.AddMinutes(1), result.Binding!.BoundAt);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
