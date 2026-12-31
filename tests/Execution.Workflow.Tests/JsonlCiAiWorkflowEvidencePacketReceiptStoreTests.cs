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
            "TrentBest/TheSingularityWorkshop.Execution", "refs/heads/feature/task-1",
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
            1, mapping.TaskId, mapping.CorrelationId, mapping.Repository, "feature/task-1",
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
    public void ExactPacketReplayIsDuplicateEvenWhenHostRetryTimestampChanges()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var bytes = Encoding.UTF8.GetBytes("""{"packet":true}""");
            var store = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Appended,
                store.Stage(context.Dispatch, context.Attempt, bytes, Created.AddMinutes(8)));
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Duplicate,
                store.Stage(context.Dispatch, context.Attempt, bytes, Created.AddMinutes(9)));
            Assert.Single(store.GetAll());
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
    public void ReloadRequiresAHostIssuedTrustDecision()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var store = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            store.Stage(context.Dispatch, context.Attempt,
                Encoding.UTF8.GetBytes("""{"contractVersion":1,"schema":"ciai.workflow-evidence.v1"}"""),
                Created.AddMinutes(8));

            Assert.Throws<ArgumentNullException>(() => store.LoadValidated(
                context.Dispatch, context.Attempt, trustDecision: null!,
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
    [Fact]
    public void ReloadReevaluatesCurrentWorkflowTrustDecisionAndRequiredCheckRegistration()
    {
        var path = Path.Combine(Path.GetTempPath(), $"execution-ciai-packet-{Guid.NewGuid():N}.jsonl");
        try
        {
            var context = Context();
            var fixture = CreateCanonicalPacket(context);
            var store = new JsonlCiAiWorkflowEvidencePacketReceiptStore(path);
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Appended,
                store.Stage(context.Dispatch, context.Attempt, fixture.PacketBytes, Created.AddMinutes(8)));

            var accepted = store.LoadValidated(
                context.Dispatch, context.Attempt, fixture.TrustedDecision, fixture.RequiredChecks);
            Assert.True(accepted.WorkflowDefinitionTrusted);
            Assert.True(accepted.IsSuccessful);

            var changedTrustDecision = fixture.Policy.Evaluate(
                fixture.Provenance, fixture.WorkflowBytes,
                Encoding.UTF8.GetBytes("name: changed approved workflow"));
            Assert.False(changedTrustDecision.IsTrusted);
            var rejectedByCurrentTrust = store.LoadValidated(
                context.Dispatch, context.Attempt, changedTrustDecision, fixture.RequiredChecks);
            Assert.False(rejectedByCurrentTrust.WorkflowDefinitionTrusted);
            Assert.False(rejectedByCurrentTrust.IsSuccessful);

            var changedRequiredChecks = new[]
            {
                new TheSingularityWorkshop.CiAi.CiWorkflowRequiredCheckBinding("security", "security")
            };
            Assert.Throws<InvalidDataException>(() => store.LoadValidated(
                context.Dispatch, context.Attempt, fixture.TrustedDecision, changedRequiredChecks));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static (byte[] PacketBytes,
        TheSingularityWorkshop.CiAi.CiWorkflowProvenanceRecord Provenance,
        TheSingularityWorkshop.CiAi.CiWorkflowDefinitionTrustPolicy Policy,
        TheSingularityWorkshop.CiAi.CiWorkflowDefinitionTrustDecision TrustedDecision,
        TheSingularityWorkshop.CiAi.CiWorkflowRequiredCheckBinding[] RequiredChecks,
        byte[] WorkflowBytes) CreateCanonicalPacket(
            (CiAiRequestTaskMappingSnapshot Dispatch, WorkTaskRepairAttempt Attempt) context)
    {
        var mapping = context.Dispatch.Mapping;
        var binding = context.Dispatch.RunBinding!;
        var provenanceJson = $$"""
        {
          "schema": "{{TheSingularityWorkshop.CiAi.CiWorkflowProvenanceRecord.CurrentSchema}}",
          "repository": "{{mapping.Repository}}",
          "runId": {{binding.RunId}},
          "runAttempt": {{binding.RunAttempt}},
          "workflow": {
            "ref": "{{mapping.Repository}}/{{mapping.WorkflowPath}}@{{binding.WorkflowRef}}",
            "sha": "{{binding.WorkflowSha}}"
          },
          "event": {
            "name": "workflow_dispatch",
            "ref": "{{binding.WorkflowRef}}",
            "sha": "{{binding.WorkflowSha}}",
            "pullRequest": null
          },
          "checkout": {
            "ref": "{{binding.CandidateRef}}",
            "sha": "{{binding.CandidateSha}}"
          }
        }
        """;
        var provenanceBytes = Encoding.UTF8.GetBytes(provenanceJson);
        var provenance = TheSingularityWorkshop.CiAi.CiWorkflowProvenanceRecord.ParseAndValidate(
            provenanceBytes, mapping.Repository, binding.RunId, binding.RunAttempt,
            Convert.ToHexString(SHA256.HashData(provenanceBytes)));

        var job = new TheSingularityWorkshop.CiAi.CiWorkflowJobObservation(
            9001, binding.RunId, binding.RunAttempt, "build", "completed", "success",
            new Uri($"https://github.com/{mapping.Repository}/actions/runs/{binding.RunId}/job/9001"),
            Array.AsReadOnly(new[]
            {
                new TheSingularityWorkshop.CiAi.CiWorkflowStepObservation(
                    1, "Resolve candidate", "completed", "success", "2026-10-31T00:05:30Z"),
                new TheSingularityWorkshop.CiAi.CiWorkflowStepObservation(
                    2, "Verify candidate", "completed", "success", "2026-10-31T00:05:45Z")
            }))
        {
            StartedAt = Created.AddMinutes(5),
            CompletedAt = Created.AddMinutes(6)
        };
        var observedRun = new TheSingularityWorkshop.CiAi.CiWorkflowRunEvidenceObservation(
            mapping.Repository, mapping.WorkflowPath, binding.RunId, binding.RunAttempt,
            binding.WorkflowRef, binding.WorkflowSha, "workflow_dispatch", "Build",
            TheSingularityWorkshop.CiAi.CiRunStatus.Completed,
            TheSingularityWorkshop.CiAi.CiRunConclusion.Success,
            new Uri($"https://github.com/{mapping.Repository}/actions/runs/{binding.RunId}"),
            Created.AddMinutes(7), Array.AsReadOnly(new[] { job }), true, true,
            candidateCheckoutEvidence: new TheSingularityWorkshop.CiAi.CiWorkflowCandidateCheckoutEvidence(
                binding.CandidateRef, binding.CandidateSha, "build",
                "Resolve candidate", "Verify candidate"));

        var requiredChecks = new[]
        {
            new TheSingularityWorkshop.CiAi.CiWorkflowRequiredCheckBinding("build", "build")
        };
        var workflowBytes = Encoding.UTF8.GetBytes("name: Build\non: push\n");
        var policy = new TheSingularityWorkshop.CiAi.CiWorkflowDefinitionTrustPolicy(
            mapping.Repository, mapping.WorkflowPath, binding.WorkflowRef, binding.WorkflowSha);
        var trustDecision = policy.Evaluate(provenance, workflowBytes, workflowBytes);
        var packet = TheSingularityWorkshop.CiAi.CiWorkflowEvidencePacket
            .FromValidatedProvenance(observedRun, provenance, trustDecision,
                candidateCheckoutEvidence: new TheSingularityWorkshop.CiAi.CiWorkflowCandidateCheckoutEvidence(
                    binding.CandidateRef, binding.CandidateSha, "build",
                    "Resolve candidate", "Verify candidate"))
            .WithRequiredChecks(requiredChecks);
        return (Encoding.UTF8.GetBytes(packet.ToJson(indented: false)),
            provenance, policy, trustDecision, requiredChecks, workflowBytes);
    }

}
