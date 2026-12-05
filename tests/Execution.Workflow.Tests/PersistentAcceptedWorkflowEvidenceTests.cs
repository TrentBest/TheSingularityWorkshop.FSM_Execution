using System.Security.Cryptography;
using System.Text;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class PersistentAcceptedWorkflowEvidenceTests
{
    private const string Repository = "owner/repo";
    private const string WorkflowPath = ".github/workflows/ci.yml";
    private const string JobKey = "fsm-api-proof";
    private const string JobName = "Build, execute, and capture state evidence";
    private const string WorkflowSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string EventSha = "dddddddddddddddddddddddddddddddddddddddd";
    private const string CandidateSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string CandidateRef = "refs/heads/feature/task-1";
    private const long RunId = 42;
    private const int RunAttempt = 1;
    private static readonly DateTimeOffset CreatedAt = DateTimeOffset.Parse("2026-11-27T10:00:00Z");
    private static readonly DateTimeOffset ValidationStartedAt = CreatedAt.AddMinutes(10);
    private static readonly DateTimeOffset ObservedAt = CreatedAt.AddMinutes(40);
    private static readonly DateTimeOffset DecisionAt = CreatedAt.AddMinutes(41);

    [Fact]
    public void AcceptedEvidenceAppliesFromDurablePacketAndRedeliverySurvivesRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), "execution-accepted-evidence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var taskPath = Path.Combine(root, "tasks.jsonl");
            var attemptPath = Path.Combine(root, "attempts.jsonl");
            var mappingPath = Path.Combine(root, "mappings.jsonl");
            var packetPath = Path.Combine(root, "packets");

            var mappings = CreateMappingJournal(mappingPath);
            var packets = new JsonlCiAiWorkflowEvidencePacketStore(packetPath);
            var attempts = new JsonlWorkTaskRepairAttemptJournal(attemptPath);
            var tasks = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(taskPath), attempts, requestMappingJournal: mappings);

            tasks.Submit(new WorkTaskRequest(
                1, "task-1", "correlation-1", Repository, 10,
                "https://github.com/owner/repo/issues/10",
                new string('c', 40), new[] { "src", "tests" }, 3));
            var claimed = tasks.Claim("task-1", "agent-1", TimeSpan.FromHours(1), CreatedAt);
            var leaseId = claimed.Lease!.LeaseId;
            tasks.Transition("task-1", leaseId, WorkTaskStatus.Investigating,
                CreatedAt.AddMinutes(2), "Investigate the failing candidate.");
            tasks.Transition("task-1", leaseId, WorkTaskStatus.Implementing,
                CreatedAt.AddMinutes(5), "Prepare the candidate.");
            tasks.Transition("task-1", leaseId, WorkTaskStatus.Validating,
                ValidationStartedAt, "Validate the exact candidate.");

            var packet = CreatePacket();
            var packetBytes = new UTF8Encoding(false, true).GetBytes(packet.ToJson());
            var digest = Convert.ToHexString(SHA256.HashData(packetBytes)).ToLowerInvariant();
            Assert.Equal(CiAiWorkflowEvidencePacketStoreOutcome.Stored,
                packets.Store("task-1", "correlation-1", Repository, RunId, RunAttempt,
                    CandidateSha, digest, packetBytes, ObservedAt));

            var accepted = new ExecutionAcceptedCiAiWorkflowEvidence(packet, digest);
            var result = tasks.ApplyAcceptedWorkflowEvidence(
                "task-1", leaseId, "request-task-1", accepted, packets,
                TimeSpan.FromHours(4), DecisionAt);

            Assert.Equal(WorkTaskStatus.RepairRequired, result.Status);
            Assert.Equal(CiWorkflowEvidencePacket.CurrentSchema, result.Events[^1].EvidenceSchema);
            Assert.Equal(digest, result.Events[^1].EvidencePayloadSha256);
            var attempt = Assert.Single(attempts.GetAttempts("task-1"));
            Assert.Equal(CandidateSha, attempt.CandidateSha);
            Assert.Equal(RunId, attempt.CiRunId);
            Assert.Equal(RunAttempt, attempt.CiRunAttempt);
            Assert.Equal(digest, attempt.EvidencePayloadSha256);
            Assert.True(attempt.EvidenceComplete);
            Assert.False(attempt.IsSuccessful);
            Assert.True(attempt.HasActionableDiagnostics);

            // Reopen every durable store to prove that a duplicate delivery is a read-only success.
            var replayedMappings = new JsonlCiAiRequestTaskMappingJournal(mappingPath);
            var replayedPackets = new JsonlCiAiWorkflowEvidencePacketStore(packetPath);
            var replayedAttempts = new JsonlWorkTaskRepairAttemptJournal(attemptPath);
            var replayedTasks = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(taskPath), replayedAttempts,
                requestMappingJournal: replayedMappings);

            var duplicate = replayedTasks.ApplyAcceptedWorkflowEvidence(
                "task-1", leaseId, "request-task-1", accepted, replayedPackets,
                TimeSpan.FromHours(4), DecisionAt.AddMinutes(1));

            Assert.Equal(WorkTaskStatus.RepairRequired, duplicate.Status);
            Assert.Equal(result.Events.Count, duplicate.Events.Count);
            Assert.Single(replayedAttempts.GetAttempts("task-1"));
            Assert.Equal(digest, duplicate.Events[^1].EvidencePayloadSha256);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AcceptedEvidenceWithWrongDigestCannotAppendAttemptOrChangeTask()
    {
        var root = Path.Combine(Path.GetTempPath(), "execution-rejected-evidence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var mappingPath = Path.Combine(root, "mappings.jsonl");
            var mappings = CreateMappingJournal(mappingPath);
            var packets = new JsonlCiAiWorkflowEvidencePacketStore(Path.Combine(root, "packets"));
            var attempts = new JsonlWorkTaskRepairAttemptJournal(Path.Combine(root, "attempts.jsonl"));
            var tasks = new PersistentWorkTaskCoordinator(
                new JsonlWorkTaskStore(Path.Combine(root, "tasks.jsonl")), attempts,
                requestMappingJournal: mappings);

            tasks.Submit(new WorkTaskRequest(
                1, "task-1", "correlation-1", Repository, 10,
                "https://github.com/owner/repo/issues/10",
                new string('c', 40), new[] { "src" }, 3));
            var claimed = tasks.Claim("task-1", "agent-1", TimeSpan.FromHours(1), CreatedAt);
            var leaseId = claimed.Lease!.LeaseId;
            tasks.Transition("task-1", leaseId, WorkTaskStatus.Investigating,
                CreatedAt.AddMinutes(2), "Investigate.");
            tasks.Transition("task-1", leaseId, WorkTaskStatus.Implementing,
                CreatedAt.AddMinutes(5), "Implement.");
            tasks.Transition("task-1", leaseId, WorkTaskStatus.Validating,
                ValidationStartedAt, "Validate.");

            var packet = CreatePacket();
            var bytes = new UTF8Encoding(false, true).GetBytes(packet.ToJson());
            var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            packets.Store("task-1", "correlation-1", Repository, RunId, RunAttempt,
                CandidateSha, digest, bytes, ObservedAt);
            var wrongDigest = new string('0', 64);
            var accepted = new ExecutionAcceptedCiAiWorkflowEvidence(packet, wrongDigest);

            Assert.Throws<UnauthorizedAccessException>(() => tasks.ApplyAcceptedWorkflowEvidence(
                "task-1", leaseId, "request-task-1", accepted, packets,
                TimeSpan.FromHours(4), DecisionAt));
            Assert.Equal(WorkTaskStatus.Validating, tasks.GetSnapshot("task-1").Status);
            Assert.Empty(attempts.GetAttempts("task-1"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static JsonlCiAiRequestTaskMappingJournal CreateMappingJournal(string path)
    {
        var journal = new JsonlCiAiRequestTaskMappingJournal(path);
        var mapping = new CiAiRequestTaskMapping(
            1, "request-task-1", "operation-task-1", "idempotency-task-1",
            "task-1", "correlation-1", Repository, CandidateRef, CandidateSha,
            WorkflowPath, "refs/heads/development", WorkflowSha, JobName,
            "Resolve candidate", "Verify candidate checkout", "ciai-production",
            "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", CreatedAt, CreatedAt.AddHours(2), TrustedEventSha: EventSha)
        {
            JobKey = JobKey,
            SourceArtifactName = "ciai-workflow-evidence"
        }.Validate();
        Assert.Equal(CiAiRequestMappingAppendOutcome.Appended, journal.CreateDispatchIntent(mapping));
        var binding = new CiAiDispatchRunBinding(
            RunId, RunAttempt, Repository, WorkflowPath, "refs/heads/development",
            WorkflowSha, CandidateRef, CandidateSha, "workflow_dispatch",
            CreatedAt.AddMinutes(1), EventSha: EventSha);
        Assert.Equal(CiAiRequestMappingAppendOutcome.Appended,
            journal.BindRun(mapping.RequestId, binding, CreatedAt.AddMinutes(1)));
        return journal;
    }

    private static CiWorkflowEvidencePacket CreatePacket()
    {
        Assert.Equal(WorkTaskRepairAttempt.RequiredEvidenceSchema, CiWorkflowEvidencePacket.CurrentSchema);
        var provenanceJson = """
        {
          "schema": "__SCHEMA__",
          "repository": "owner/repo",
          "runId": 42,
          "runAttempt": 1,
          "workflow": {
            "ref": "owner/repo/.github/workflows/ci.yml@refs/heads/development",
            "sha": "__WORKFLOW_SHA__"
          },
          "event": {
            "name": "workflow_dispatch",
            "ref": "refs/heads/development",
            "sha": "__EVENT_SHA__",
            "pullRequest": null
          },
          "checkout": {
            "ref": "refs/heads/feature/task-1",
            "sha": "__CANDIDATE_SHA__"
          }
        }
        """;
        provenanceJson = provenanceJson
            .Replace("__SCHEMA__", CiWorkflowProvenanceRecord.CurrentSchema, StringComparison.Ordinal)
            .Replace("__WORKFLOW_SHA__", WorkflowSha, StringComparison.Ordinal)
            .Replace("__EVENT_SHA__", EventSha, StringComparison.Ordinal)
            .Replace("__CANDIDATE_SHA__", CandidateSha, StringComparison.Ordinal);
        var provenanceBytes = Encoding.UTF8.GetBytes(provenanceJson);
        var provenance = CiWorkflowProvenanceRecord.ParseAndValidate(
            provenanceBytes, Repository, RunId, RunAttempt,
            Convert.ToHexString(SHA256.HashData(provenanceBytes)));

        var steps = Array.AsReadOnly(new[]
        {
            new CiWorkflowStepObservation(1, "Resolve candidate", "completed", "success", ObservedAt.ToString("O")),
            new CiWorkflowStepObservation(2, "Verify candidate checkout", "completed", "success", ObservedAt.ToString("O"))
        });
        var job = new CiWorkflowJobObservation(
            100, RunId, RunAttempt, JobName, "completed", "failure",
            new Uri($"https://github.com/{Repository}/actions/runs/{RunId}/job/100"), steps)
        {
            StartedAt = ValidationStartedAt,
            CompletedAt = ObservedAt.AddMinutes(-1)
        };
        var checkout = new CiWorkflowCandidateCheckoutEvidence(
            CandidateRef, CandidateSha, JobName, "Resolve candidate", "Verify candidate checkout");
        var observed = new CiWorkflowRunEvidenceObservation(
            Repository, WorkflowPath, RunId, RunAttempt,
            "refs/heads/development", EventSha, "workflow_dispatch", "CI",
            CiRunStatus.Completed, CiRunConclusion.Failure,
            new Uri($"https://github.com/{Repository}/actions/runs/{RunId}"),
            ObservedAt, Array.AsReadOnly(new[] { job }), true, true,
            candidateCheckoutEvidence: checkout);
        return CiWorkflowEvidencePacket.FromValidatedProvenance(
            observed, provenance, workflowDefinitionTrusted: true,
            candidateCheckoutEvidence: checkout).WithRequiredChecks(
                new[] { new CiWorkflowRequiredCheckBinding(JobKey, JobName) });
    }
}
