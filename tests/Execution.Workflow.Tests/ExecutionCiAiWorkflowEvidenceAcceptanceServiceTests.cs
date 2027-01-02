using System.Security.Cryptography;
using System.Text;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class ExecutionCiAiWorkflowEvidenceAcceptanceServiceTests
{
    private static readonly DateTimeOffset Created =
        new(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AlreadyAppliedReplayIsRejectedWhenCurrentWorkflowTrustHasBeenRevoked()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"execution-ciai-acceptance-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var context = CreateContext();
            var taskStore = new JsonlWorkTaskStore(Path.Combine(directory, "tasks.jsonl"));
            var attemptJournal = new JsonlWorkTaskRepairAttemptJournal(Path.Combine(directory, "attempts.jsonl"));
            using var tasks = new PersistentWorkTaskCoordinator(taskStore, attemptJournal);
            tasks.Submit(new WorkTaskRequest(
                1, context.Dispatch.Mapping.TaskId, context.Dispatch.Mapping.CorrelationId,
                context.Dispatch.Mapping.Repository, 1,
                "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/1",
                context.Dispatch.Mapping.CandidateSha,
                new[] { "src/Execution.Workflow", "tests/Execution.Workflow.Tests" }, 3));
            var claimed = tasks.Claim(context.Dispatch.Mapping.TaskId, "acceptance-test",
                TimeSpan.FromMinutes(30), Created);
            tasks.Transition(context.Dispatch.Mapping.TaskId, claimed.Lease!.LeaseId,
                WorkTaskStatus.Investigating, Created.AddMinutes(1), "inspect candidate");
            tasks.Transition(context.Dispatch.Mapping.TaskId, claimed.Lease.LeaseId,
                WorkTaskStatus.Implementing, Created.AddMinutes(2), "implement candidate");
            tasks.Transition(context.Dispatch.Mapping.TaskId, claimed.Lease.LeaseId,
                WorkTaskStatus.Validating, Created.AddMinutes(3), "validate candidate");

            var receipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(
                Path.Combine(directory, "packets.jsonl"));
            var service = new ExecutionCiAiWorkflowEvidenceAcceptanceService(
                receipts, attemptJournal, tasks, TimeSpan.FromMinutes(30));

            var accepted = service.Accept(context.Dispatch, context.PacketBytes,
                context.TrustedDecision, context.RequiredChecks, Created.AddMinutes(8));
            Assert.Equal(CiAiWorkflowEvidenceAcceptanceOutcome.Accepted, accepted.Outcome);
            Assert.Equal(WorkTaskStatus.ReviewReady, accepted.Task.Status);
            var acceptedEvents = accepted.Task.Events.ToArray();

            // Simulate a process restart by reopening every JSONL journal and rebuilding the
            // FSM_API-backed coordinator before replaying the exact provider delivery.
            var restartedReceipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(
                Path.Combine(directory, "packets.jsonl"));
            var restartedAttempts = new JsonlWorkTaskRepairAttemptJournal(
                Path.Combine(directory, "attempts.jsonl"));
            using var restartedTasks = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(Path.Combine(directory, "tasks.jsonl")), restartedAttempts);
            var restartedService = new ExecutionCiAiWorkflowEvidenceAcceptanceService(
                restartedReceipts, restartedAttempts, restartedTasks, TimeSpan.FromMinutes(30));
            var recovered = restartedService.Accept(context.Dispatch, context.PacketBytes,
                context.TrustedDecision, context.RequiredChecks, Created.AddMinutes(9));
            Assert.Equal(CiAiWorkflowEvidenceAcceptanceOutcome.AlreadyApplied, recovered.Outcome);
            Assert.Equal(acceptedEvents, recovered.Task.Events);
            Assert.Single(restartedAttempts.GetAttempts(context.Dispatch.Mapping.TaskId));
            Assert.Single(restartedReceipts.GetAll());

            // An exact delivery retry must revalidate the staged receipt and remain idempotent
            // after the FSM_API-backed task event is already durable.
            var replay = service.Accept(context.Dispatch, context.PacketBytes,
                context.TrustedDecision, context.RequiredChecks, Created.AddMinutes(9));
            Assert.Equal(CiAiWorkflowEvidenceAcceptanceOutcome.AlreadyApplied, replay.Outcome);
            Assert.Equal(acceptedEvents, replay.Task.Events);

            // Same dispatch/run identity with different exact packet bytes is a conflict,
            // even when the JSON payload remains semantically equivalent.
            var conflictingBytes = context.PacketBytes.Concat(new byte[] { (byte)' ' }).ToArray();
            var conflict = Assert.Throws<InvalidDataException>(() => service.Accept(
                context.Dispatch, conflictingBytes, context.TrustedDecision,
                context.RequiredChecks, Created.AddMinutes(10)));
            Assert.Contains("different packet", conflict.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(acceptedEvents, tasks.GetSnapshot(context.Dispatch.Mapping.TaskId).Events);
            Assert.Single(attemptJournal.GetAttempts(context.Dispatch.Mapping.TaskId));
            Assert.Single(receipts.GetAll());

            var revokedTrust = context.Policy.Evaluate(
                context.Provenance, context.WorkflowBytes,
                Encoding.UTF8.GetBytes("name: changed approved workflow"));

            Assert.False(revokedTrust.IsTrusted);
            var exception = Assert.Throws<InvalidDataException>(() => service.Accept(
                context.Dispatch, context.PacketBytes, revokedTrust,
                context.RequiredChecks, Created.AddMinutes(9)));
            Assert.Contains("not trusted", exception.Message, StringComparison.OrdinalIgnoreCase);

            Assert.Equal(acceptedEvents, tasks.GetSnapshot(context.Dispatch.Mapping.TaskId).Events);
            Assert.Single(attemptJournal.GetAttempts(context.Dispatch.Mapping.TaskId));
            Assert.Single(receipts.GetAll());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ReceiptStagedBeforeCrashIsAppliedExactlyOnceAfterRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"execution-ciai-receipt-crash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var context = CreateContext();
            var attempt = CreateAttempt(context);
            var tasks = CreateValidatingTask(directory, context, out var attempts);
            using (tasks)
            {
                var receipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(
                    Path.Combine(directory, "packets.jsonl"));
                Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Appended,
                    receipts.Stage(context.Dispatch, attempt, context.PacketBytes, Created.AddMinutes(8)));
                Assert.Empty(attempts.GetAttempts(context.Dispatch.Mapping.TaskId));
            }

            var restartedReceipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(
                Path.Combine(directory, "packets.jsonl"));
            var restartedAttempts = new JsonlWorkTaskRepairAttemptJournal(
                Path.Combine(directory, "attempts.jsonl"));
            using var restartedTasks = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(Path.Combine(directory, "tasks.jsonl")), restartedAttempts);
            var service = new ExecutionCiAiWorkflowEvidenceAcceptanceService(
                restartedReceipts, restartedAttempts, restartedTasks, TimeSpan.FromMinutes(30));

            var recovered = service.Accept(context.Dispatch, context.PacketBytes,
                context.TrustedDecision, context.RequiredChecks, Created.AddMinutes(9));

            Assert.Equal(CiAiWorkflowEvidenceAcceptanceOutcome.Accepted, recovered.Outcome);
            Assert.Equal(WorkTaskStatus.ReviewReady, recovered.Task.Status);
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Duplicate, recovered.ReceiptOutcome);
            Assert.Equal(WorkTaskRepairAttemptAppendOutcome.Appended, recovered.AttemptOutcome);
            Assert.Single(restartedReceipts.GetAll());
            Assert.Single(restartedAttempts.GetAttempts(context.Dispatch.Mapping.TaskId));
            Assert.Single(recovered.Task.Events.Where(item => item.CiRunId == attempt.CiRunId &&
                item.CiRunAttempt == attempt.CiRunAttempt &&
                item.EvidencePayloadSha256 == attempt.EvidencePayloadSha256));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RepairAttemptAppendedBeforeCrashIsAppliedExactlyOnceAfterRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"execution-ciai-attempt-crash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var context = CreateContext();
            var attempt = CreateAttempt(context);
            var tasks = CreateValidatingTask(directory, context, out var attempts);
            using (tasks)
            {
                var receipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(
                    Path.Combine(directory, "packets.jsonl"));
                Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Appended,
                    receipts.Stage(context.Dispatch, attempt, context.PacketBytes, Created.AddMinutes(8)));
                Assert.Equal(WorkTaskRepairAttemptAppendOutcome.Appended, attempts.Append(attempt));
            }

            var restartedReceipts = new JsonlCiAiWorkflowEvidencePacketReceiptStore(
                Path.Combine(directory, "packets.jsonl"));
            var restartedAttempts = new JsonlWorkTaskRepairAttemptJournal(
                Path.Combine(directory, "attempts.jsonl"));
            using var restartedTasks = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(Path.Combine(directory, "tasks.jsonl")), restartedAttempts);
            var service = new ExecutionCiAiWorkflowEvidenceAcceptanceService(
                restartedReceipts, restartedAttempts, restartedTasks, TimeSpan.FromMinutes(30));

            var recovered = service.Accept(context.Dispatch, context.PacketBytes,
                context.TrustedDecision, context.RequiredChecks, Created.AddMinutes(9));

            Assert.Equal(CiAiWorkflowEvidenceAcceptanceOutcome.Accepted, recovered.Outcome);
            Assert.Equal(WorkTaskStatus.ReviewReady, recovered.Task.Status);
            Assert.Equal(CiAiWorkflowEvidencePacketReceiptAppendOutcome.Duplicate, recovered.ReceiptOutcome);
            Assert.Equal(WorkTaskRepairAttemptAppendOutcome.Duplicate, recovered.AttemptOutcome);
            Assert.Single(restartedReceipts.GetAll());
            Assert.Single(restartedAttempts.GetAttempts(context.Dispatch.Mapping.TaskId));
            Assert.Single(recovered.Task.Events.Where(item => item.CiRunId == attempt.CiRunId &&
                item.CiRunAttempt == attempt.CiRunAttempt &&
                item.EvidencePayloadSha256 == attempt.EvidencePayloadSha256));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static PersistentWorkTaskCoordinator CreateValidatingTask(
        string directory, AcceptanceContext context, out JsonlWorkTaskRepairAttemptJournal attempts)
    {
        var taskStore = new JsonlWorkTaskStore(Path.Combine(directory, "tasks.jsonl"));
        attempts = new JsonlWorkTaskRepairAttemptJournal(Path.Combine(directory, "attempts.jsonl"));
        var tasks = new PersistentWorkTaskCoordinator(taskStore, attempts);
        tasks.Submit(new WorkTaskRequest(
            1, context.Dispatch.Mapping.TaskId, context.Dispatch.Mapping.CorrelationId,
            context.Dispatch.Mapping.Repository, 1,
            "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/1",
            context.Dispatch.Mapping.CandidateSha,
            new[] { "src/Execution.Workflow", "tests/Execution.Workflow.Tests" }, 3));
        var claimed = tasks.Claim(context.Dispatch.Mapping.TaskId, "acceptance-crash-test",
            TimeSpan.FromMinutes(30), Created);
        tasks.Transition(context.Dispatch.Mapping.TaskId, claimed.Lease!.LeaseId,
            WorkTaskStatus.Investigating, Created.AddMinutes(1), "inspect candidate");
        tasks.Transition(context.Dispatch.Mapping.TaskId, claimed.Lease.LeaseId,
            WorkTaskStatus.Implementing, Created.AddMinutes(2), "implement candidate");
        tasks.Transition(context.Dispatch.Mapping.TaskId, claimed.Lease.LeaseId,
            WorkTaskStatus.Validating, Created.AddMinutes(3), "validate candidate");
        return tasks;
    }

    private static WorkTaskRepairAttempt CreateAttempt(AcceptanceContext context)
    {
        var binding = context.Dispatch.RunBinding!;
        var digest = Convert.ToHexString(SHA256.HashData(context.PacketBytes)).ToLowerInvariant();
        var packet = TheSingularityWorkshop.CiAi.CiWorkflowEvidencePacket.FromJson(
            Encoding.UTF8.GetString(context.PacketBytes), context.Dispatch.Mapping.Repository,
            binding.RunId, binding.RunAttempt, digest, context.TrustedDecision,
            expectedRequiredChecks: context.RequiredChecks);
        return new WorkTaskRepairAttempt(
            WorkTaskRepairAttempt.CurrentSchemaVersion,
            context.Dispatch.Mapping.TaskId, context.Dispatch.Mapping.CorrelationId,
            context.Dispatch.Mapping.Repository,
            context.Dispatch.Mapping.CandidateRef["refs/heads/".Length..],
            context.Dispatch.Mapping.WorkflowPath, Created, 1,
            context.Dispatch.Mapping.CandidateSha, binding.RunId, binding.RunAttempt,
            digest, packet.EvidenceComplete, packet.IsSuccessful, packet.HasActionableDiagnostics,
            packet.DiagnosticsFingerprint, packet.StartedAt, packet.ObservedAt).Validate();
    }

    private static AcceptanceContext CreateContext()
    {
        var mapping = new CiAiRequestTaskMapping(
            1, "request-1", "operation-1", "idempotency-1", "task-1", "correlation-1",
            "TrentBest/TheSingularityWorkshop.FSM_Execution", "refs/heads/feature/task-1",
            new string('a', 40), ".github/workflows/build.yml",
            "refs/heads/development", new string('b', 40), "build", "Resolve candidate",
            "Verify candidate", "ciai-production", "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", Created, Created.AddHours(2));
        var binding = new CiAiDispatchRunBinding(
            456, 1, mapping.Repository, mapping.WorkflowPath, mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha, mapping.CandidateRef, mapping.CandidateSha,
            "workflow_dispatch", Created.AddMinutes(5));
        var dispatch = new CiAiRequestTaskMappingSnapshot(mapping, binding, false);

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
        var trustedDecision = policy.Evaluate(provenance, workflowBytes, workflowBytes);
        var packet = TheSingularityWorkshop.CiAi.CiWorkflowEvidencePacket
            .FromValidatedProvenance(observedRun, provenance, trustedDecision,
                candidateCheckoutEvidence: new TheSingularityWorkshop.CiAi.CiWorkflowCandidateCheckoutEvidence(
                    binding.CandidateRef, binding.CandidateSha, "build",
                    "Resolve candidate", "Verify candidate"))
            .WithRequiredChecks(requiredChecks);

        return new AcceptanceContext(dispatch,
            Encoding.UTF8.GetBytes(packet.ToJson(indented: false)),
            provenance, policy, trustedDecision, requiredChecks, workflowBytes);
    }

    private sealed record AcceptanceContext(
        CiAiRequestTaskMappingSnapshot Dispatch,
        byte[] PacketBytes,
        TheSingularityWorkshop.CiAi.CiWorkflowProvenanceRecord Provenance,
        TheSingularityWorkshop.CiAi.CiWorkflowDefinitionTrustPolicy Policy,
        TheSingularityWorkshop.CiAi.CiWorkflowDefinitionTrustDecision TrustedDecision,
        TheSingularityWorkshop.CiAi.CiWorkflowRequiredCheckBinding[] RequiredChecks,
        byte[] WorkflowBytes);
}
