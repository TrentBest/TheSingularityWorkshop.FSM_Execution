using System.Text;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class ExecutionCiAiWorkflowEvidenceAcceptanceServiceTests
{
    private static readonly DateTimeOffset Created =
        new(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);

    private static CiAiRequestTaskMapping Mapping() =>
        new(1, "request-1", "operation-1", "idempotency-1", "task-1", "correlation-1",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", "refs/heads/work/task-1",
            new string('a', 40), ".github/workflows/build.yml",
            "refs/heads/development", new string('b', 40), "build", "Resolve candidate",
            "Verify candidate", "ciai-production", "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", Created, Created.AddHours(2));

    [Fact]
    public void RejectsCancelledDispatchBeforeParsingOrWritingAnyEvidence()
    {
        var root = Path.Combine(Path.GetTempPath(), $"execution-ciai-accept-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var receipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(Path.Combine(root, "packets.jsonl"));
            var attempts = new JsonlWorkTaskRepairAttemptJournal(Path.Combine(root, "attempts.jsonl"));
            using var tasks = new PersistentWorkTaskCoordinator(new JsonlWorkTaskStore(Path.Combine(root, "tasks.jsonl")), attempts);
            var service = new ExecutionCiAiWorkflowEvidenceAcceptanceService(
                receipts, attempts, tasks, TimeSpan.FromHours(1));
            var mapping = Mapping();
            var dispatch = new CiAiRequestTaskMappingSnapshot(mapping, null, true);

            Assert.Throws<InvalidOperationException>(() => service.Accept(
                dispatch, Encoding.UTF8.GetBytes("not-json"), workflowDefinitionTrusted: false,
                Array.Empty<CiWorkflowRequiredCheckBinding>(), Created.AddMinutes(10)));
            Assert.Empty(receipts.GetAll());
            Assert.Empty(attempts.GetAll());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RejectsNonCanonicalV1PacketBeforeCreatingAReceiptOrRepairAttempt()
    {
        var root = Path.Combine(Path.GetTempPath(), $"execution-ciai-accept-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var receipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(Path.Combine(root, "packets.jsonl"));
            var attempts = new JsonlWorkTaskRepairAttemptJournal(Path.Combine(root, "attempts.jsonl"));
            using var tasks = new PersistentWorkTaskCoordinator(new JsonlWorkTaskStore(Path.Combine(root, "tasks.jsonl")), attempts);
            var service = new ExecutionCiAiWorkflowEvidenceAcceptanceService(
                receipts, attempts, tasks, TimeSpan.FromHours(1));
            var mapping = Mapping();
            var binding = new CiAiDispatchRunBinding(
                456, 1, mapping.Repository, mapping.WorkflowPath, mapping.TrustedWorkflowRef,
                mapping.TrustedWorkflowSha, mapping.CandidateRef, mapping.CandidateSha,
                "workflow_dispatch", Created.AddMinutes(5));
            var dispatch = new CiAiRequestTaskMappingSnapshot(mapping, binding, false);
            var unsupported = Encoding.UTF8.GetBytes(
                """{"contractVersion":1,"schema":"ciai.workflow-evidence.v0","observedRun":{},"provenance":{}}""");

            Assert.Throws<InvalidDataException>(() => service.Accept(
                dispatch, unsupported, workflowDefinitionTrusted: false,
                Array.Empty<CiWorkflowRequiredCheckBinding>(), Created.AddMinutes(10)));
            Assert.Empty(receipts.GetAll());
            Assert.Empty(attempts.GetAll());
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
