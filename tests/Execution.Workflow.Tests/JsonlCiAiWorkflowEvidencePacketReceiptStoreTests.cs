using System.Security.Cryptography;
using System.Text;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class JsonlCiAiWorkflowEvidencePacketReceiptStoreTests
{
    private static readonly DateTimeOffset Created =
        new(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);

    private static CiAiRequestTaskMapping Mapping() =>
        new(1, "request-1", "operation-1", "idempotency-1", "task-1", "correlation-1",
            "TrentBest/TheSingularityWorkshop.Execution", "refs/heads/work/task-1",
            new string('a', 40), ".github/workflows/build.yml",
            "refs/heads/development", new string('b', 40), "build", "Resolve candidate",
            "Verify candidate", "ciai-production", "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", Created, Created.AddHours(2));

    private static (CiAiRequestTaskMappingSnapshot Dispatch, WorkTaskRepairAttempt Attempt) Context()
    {
        var mapping = Mapping();
        var binding = new CiAiDispatchRunBinding(
            456, 1, mapping.Repository, mapping.WorkflowPath, mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha, mapping.CandidateRef, mapping.CandidateSha,
            "workflow_dispatch", Created.AddMinutes(5));
        var attempt = new WorkTaskRepairAttempt(
            1, mapping.TaskId, mapping.CorrelationId, mapping.Repository, "work/task-1",
            mapping.WorkflowPath, Created, 1, mapping.CandidateSha, binding.RunId,
            binding.RunAttempt, new string('c', 64), true, false, true,
            new string('d', 64), Created.AddMinutes(6), Created.AddMinutes(7));
        return (new CiAiRequestTaskMappingSnapshot(mapping, binding, false), attempt);
    }

    [Fact]
    public void StagesExactBytesAndTreatsAnExactReplayAsDuplicateAfterRestart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var bytes = Encoding.UTF8.GetBytes("""{"contractVersion":1,"schema":"ciai.workflow-evidence.v1"}""");
            var storedAt = Created.AddMinutes(8);
            var first = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Appended,
                first.Stage(context.Dispatch, context.Attempt, bytes, storedAt));

            var restored = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Duplicate,
                restored.Stage(context.Dispatch, context.Attempt, bytes, storedAt));
            var receipt = Assert.Single(restored.GetAll());
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), receipt.PacketSha256);
            Assert.Equal(Convert.ToBase64String(bytes), receipt.PacketBase64);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void ConflictingBytesCannotReplaceAnAlreadyStagedAttempt()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var store = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Appended,
                store.Stage(context.Dispatch, context.Attempt, Encoding.UTF8.GetBytes("""{"first":true}"""),
                    Created.AddMinutes(8)));
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Conflict,
                store.Stage(context.Dispatch, context.Attempt, Encoding.UTF8.GetBytes("""{"first":false}"""),
                    Created.AddMinutes(8)));
            Assert.Single(store.GetAll());
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void RejectsStagingBeforeTheExactRunAndRepairAttemptAreBound()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var unbound = context.Dispatch with { RunBinding = null };
            var store = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            Assert.Throws<InvalidOperationException>(() =>
                store.Stage(unbound, context.Attempt, Encoding.UTF8.GetBytes("""{"packet":true}"""),
                    Created.AddMinutes(8)));
            Assert.Empty(store.GetAll());
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void ReloadUsesTheCanonicalProducerParserRatherThanTrustingStagedJson()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var store = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            store.Stage(context.Dispatch, context.Attempt,
                Encoding.UTF8.GetBytes("""{"contractVersion":1,"schema":"ciai.workflow-evidence.v0"}"""),
                Created.AddMinutes(8));

            Assert.Throws<InvalidDataException>(() => store.LoadValidated(
                context.Dispatch, context.Attempt, workflowDefinitionTrusted: false,
                expectedRequiredChecks: Array.Empty<TheSingularityWorkshop.CiAi.CiWorkflowRequiredCheckBinding>()));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void ReplayRejectsPacketBytesWhoseDurableDigestWasChanged()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var store = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            store.Stage(context.Dispatch, context.Attempt, Encoding.UTF8.GetBytes("""{"packet":true}"""),
                Created.AddMinutes(8));
            var text = File.ReadAllText(path);
            File.WriteAllText(path, text.Replace("eyJwYWNrZXQiOnRydWV9", "eyJwYWNrZXQiOmZhbHNlfQ==", StringComparison.Ordinal));

            Assert.Throws<InvalidDataException>(() => new JsonlCiAiWorkflowEvidencePacketReceiptStore(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
