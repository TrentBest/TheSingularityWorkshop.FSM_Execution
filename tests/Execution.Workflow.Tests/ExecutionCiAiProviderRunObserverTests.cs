using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class ExecutionCiAiProviderRunObserverTests
{
    [Fact]
    public async Task ObservesExactRunAttemptAndVerifiesCandidateCheckoutSteps()
    {
        var now = new DateTimeOffset(2026, 11, 27, 21, 0, 0, TimeSpan.Zero);
        var workflowSha = new string('a', 40);
        var eventSha = new string('b', 40);
        var candidateSha = new string('c', 40);
        var mapping = new CiAiRequestTaskMapping(
            1, "request-42", "operation-42", "idempotency-42",
            "task-42", "correlation-42", "TrentBest/Example",
            "refs/heads/feature/candidate", candidateSha,
            ".github/workflows/ci.yml", "refs/heads/development", workflowSha,
            "contract", "Resolve candidate", "Verify candidate checkout",
            "CiAi", "https://artifacts.example.test",
            "https://execution.example.test/api/v1/ack", "execution-read",
            now.AddHours(-1), now.AddHours(1), eventSha)
        {
            JobKey = "contract"
        };
        var runBinding = new CiAiDispatchRunBinding(
            42, 2, mapping.Repository, mapping.WorkflowPath,
            mapping.TrustedWorkflowRef, mapping.TrustedWorkflowSha,
            mapping.CandidateRef, mapping.CandidateSha,
            "workflow_dispatch", now, eventSha);
        var snapshot = new CiAiRequestTaskMappingSnapshot(mapping, runBinding, false);

        var runJson = $$"""
        {
          "total_count": 1,
          "workflow_runs": [{
            "id": 42,
            "repository": { "full_name": "TrentBest/Example" },
            "name": "CI",
            "head_sha": "{{eventSha}}",
            "status": "completed",
            "conclusion": "success",
            "html_url": "https://github.com/TrentBest/Example/actions/runs/42",
            "updated_at": "2026-11-27T20:59:00Z",
            "event": "workflow_dispatch",
            "path": ".github/workflows/ci.yml@refs/heads/development",
            "run_attempt": 2,
            "pull_requests": []
          }]
        }
        """;
        var jobsJson = """
        {
          "total_count": 1,
          "jobs": [{
            "id": 100,
            "run_id": 42,
            "run_attempt": 2,
            "name": "contract",
            "status": "completed",
            "conclusion": "success",
            "html_url": "https://github.com/TrentBest/Example/actions/runs/42/job/100",
            "started_at": "2026-11-27T20:50:00Z",
            "completed_at": "2026-11-27T20:58:00Z",
            "steps": [
              {
                "number": 1,
                "name": "Resolve candidate",
                "status": "completed",
                "conclusion": "success",
                "completed_at": "2026-11-27T20:50:30Z"
              },
              {
                "number": 2,
                "name": "Verify candidate checkout",
                "status": "completed",
                "conclusion": "success",
                "completed_at": "2026-11-27T20:51:00Z"
              }
            ]
          }]
        }
        """;

        var profile = CiWorkflowObserverProfile.CiAiDefault;
        var handler = new StubGitHubHandler(runJson, jobsJson, eventSha, profile);
        using var http = new HttpClient(handler);
        var observer = new ExecutionCiAiProviderRunObserver(http, new StaticCredentialProvider());
        var result = await observer.ObserveAsync(snapshot, profile, now);

        Assert.Equal(42, result.Run.RunId);
        Assert.Equal(2, result.Run.RunAttempt);
        Assert.Equal(mapping.WorkflowPath, result.Run.WorkflowPath);
        Assert.Equal(mapping.TrustedWorkflowRef, result.Run.WorkflowRef);
        Assert.Equal(eventSha, result.Run.WorkflowSha);
        Assert.NotEqual(workflowSha, result.Run.WorkflowSha);
        Assert.Equal(mapping.CandidateRef, result.Run.CandidateRef);
        Assert.Equal(mapping.CandidateSha, result.Run.CandidateSha);
        Assert.True(result.Run.CandidateCheckoutVerified);
        Assert.True(result.Run.IsSuccessful);
        Assert.Equal(2, result.Run.ArtifactReferences.Count);
        Assert.Equal("ciai-workflow-provenance-2", result.ProvenanceArtifact.ArtifactName);
        Assert.Equal("ciai-test-results-2", result.TestResultsArtifact.ArtifactName);
        Assert.Equal(6, handler.RequestCount);
    }

    [Fact]
    public async Task RejectsCandidateCheckoutStepNamesThatDifferFromTrustedObserverProfile()
    {
        var now = new DateTimeOffset(2026, 11, 27, 21, 0, 0, TimeSpan.Zero);
        var workflowSha = new string('a', 40);
        var eventSha = new string('b', 40);
        var candidateSha = new string('c', 40);
        var profile = new CiWorkflowObserverProfile(
            "rawwar-test",
            ".github/workflows/build.yml",
            "rawwar-workflow-provenance-{runId}-{attempt}",
            "rawwar-contract-results-{runId}-{attempt}",
            "workflow-provenance.json",
            "results.trx",
            "GitHub Actions",
            "build-and-contracts",
            "build-and-contracts",
            "Resolve CiAi candidate ref",
            "Verify CiAi candidate checkout");
        var mapping = new CiAiRequestTaskMapping(
            1, "request-rawwar", "operation-rawwar", "idempotency-rawwar",
            "task-rawwar", "correlation-rawwar", "TrentBest/raWWar",
            "refs/heads/feature/candidate", candidateSha,
            profile.WorkflowPath, "refs/heads/development", workflowSha,
            profile.RequiredJobName, "Untrusted resolve step", "Untrusted checkout step",
            profile.TestArtifactNameTemplate, "https://artifacts.example.test/",
            "https://execution.example.test/api/v1/ack", "execution-read",
            now.AddHours(-1), now.AddHours(1), eventSha)
        {
            JobKey = profile.RequiredJobKey
        };
        var runBinding = new CiAiDispatchRunBinding(
            42, 1, mapping.Repository, mapping.WorkflowPath,
            mapping.TrustedWorkflowRef, mapping.TrustedWorkflowSha,
            mapping.CandidateRef, mapping.CandidateSha,
            "workflow_dispatch", now, eventSha);
        var snapshot = new CiAiRequestTaskMappingSnapshot(mapping, runBinding, false);
        using var http = new HttpClient();
        var observer = new ExecutionCiAiProviderRunObserver(http, new StaticCredentialProvider());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            observer.ObserveAsync(snapshot, profile, now));
    }

    [Fact]
    public async Task ObserveAndAcceptBuildsAndDurablyStagesCanonicalV1Packet()
    {
        var now = new DateTimeOffset(2026, 11, 27, 21, 0, 0, TimeSpan.Zero);
        var workflowSha = new string('a', 40);
        var eventSha = new string('b', 40);
        var candidateSha = new string('c', 40);
        const string candidateRef = "refs/heads/feature/candidate";
        const string repository = "TrentBest/Example";
        var mapping = new CiAiRequestTaskMapping(
            1, "request-accept-42", "operation-accept-42", "idempotency-accept-42",
            "task-accept-42", "correlation-accept-42", repository,
            candidateRef, candidateSha,
            ".github/workflows/ci.yml", "refs/heads/development", workflowSha,
            "contract", "Resolve candidate", "Verify candidate checkout",
            "CiAi", "https://artifacts.example.test",
            "https://execution.example.test/api/v1/ack", "execution-read",
            now.AddHours(-1), now.AddHours(1), eventSha)
        {
            JobKey = "contract"
        };
        var runBinding = new CiAiDispatchRunBinding(
            42, 2, mapping.Repository, mapping.WorkflowPath,
            mapping.TrustedWorkflowRef, mapping.TrustedWorkflowSha,
            mapping.CandidateRef, mapping.CandidateSha,
            "workflow_dispatch", now, eventSha);
        var snapshot = new CiAiRequestTaskMappingSnapshot(mapping, runBinding, false);
        var runJson = $$"""
        {
          "total_count": 1,
          "workflow_runs": [{
            "id": 42,
            "repository": { "full_name": "{{repository}}" },
            "name": "CI",
            "head_sha": "{{eventSha}}",
            "status": "completed",
            "conclusion": "success",
            "html_url": "https://github.com/TrentBest/Example/actions/runs/42",
            "updated_at": "2026-11-27T20:59:00Z",
            "event": "workflow_dispatch",
            "path": ".github/workflows/ci.yml@refs/heads/development",
            "run_attempt": 2,
            "pull_requests": []
          }]
        }
        """;
        var jobsJson = """
        {
          "total_count": 1,
          "jobs": [{
            "id": 100,
            "run_id": 42,
            "run_attempt": 2,
            "name": "contract",
            "status": "completed",
            "conclusion": "success",
            "html_url": "https://github.com/TrentBest/Example/actions/runs/42/job/100",
            "started_at": "2026-11-27T20:50:00Z",
            "completed_at": "2026-11-27T20:58:00Z",
            "steps": [
              {
                "number": 1,
                "name": "Resolve candidate",
                "status": "completed",
                "conclusion": "success",
                "completed_at": "2026-11-27T20:50:30Z"
              },
              {
                "number": 2,
                "name": "Verify candidate checkout",
                "status": "completed",
                "conclusion": "success",
                "completed_at": "2026-11-27T20:51:00Z"
              }
            ]
          }]
        }
        """;
        var profile = CiWorkflowObserverProfile.CiAiDefault;
        var provenanceJson = $$"""
        {
          "schema": "{{CiWorkflowProvenanceRecord.CurrentSchema}}",
          "repository": "{{repository}}",
          "runId": 42,
          "runAttempt": 2,
          "workflow": {
            "ref": "{{repository}}/.github/workflows/ci.yml@refs/heads/development",
            "sha": "{{workflowSha}}"
          },
          "event": {
            "name": "workflow_dispatch",
            "ref": "refs/heads/development",
            "sha": "{{eventSha}}",
            "pullRequest": null
          },
          "checkout": {
            "ref": "{{candidateRef}}",
            "sha": "{{candidateSha}}"
          }
        }
        """;
        var provenanceArchive = CreateProvenanceArchive(provenanceJson);
        var handler = new StubGitHubHandler(runJson, jobsJson, eventSha, profile, provenanceArchive);
        using var http = new HttpClient(handler);
        var observer = new ExecutionCiAiProviderRunObserver(http, new StaticCredentialProvider());
        var observed = await observer.ObserveAsync(snapshot, profile, now);
        var workflowBytes = Encoding.UTF8.GetBytes("name: CI\njobs:\n  contract:\n    runs-on: ubuntu-latest\n");
        var directory = Path.Combine(Path.GetTempPath(), $"execution-ciai-accept-{Guid.NewGuid():N}");

        try
        {
            var store = new JsonlCiAiWorkflowEvidencePacketStore(directory);
            var accepted = ExecutionCiAiWorkflowEvidenceAcceptanceService.ObserveAndAccept(
                snapshot, observed, provenanceArchive, profile,
                workflowBytes, workflowBytes, store, now);

            Assert.Equal(CiWorkflowEvidencePacket.CurrentSchema, accepted.Packet.Schema);
            Assert.Equal(candidateRef, accepted.Packet.Provenance.CheckoutRef);
            Assert.Equal("refs/heads/development", accepted.Packet.Provenance.EventRef);
            Assert.Equal(workflowSha, accepted.Packet.Provenance.WorkflowSha);
            Assert.Equal(eventSha, accepted.Packet.Provenance.EventSha);
            Assert.True(accepted.Packet.WorkflowDefinitionTrusted);
            Assert.True(accepted.Packet.CheckoutVerified);
            Assert.True(accepted.Packet.EvidenceComplete);
            var requiredJob = Assert.Single(accepted.Packet.ObservedRun.Jobs.Where(
                job => job.Name == profile.RequiredJobName));
            var requiredPolicy = profile.CreateRequiredJobPolicy(runBinding.RunId, runBinding.RunAttempt);
            Assert.Equal(CiRequiredCheckStatus.Passed,
                requiredPolicy.Evaluate(accepted.Packet, requiredJob.JobId, profile.RequiredJobKey));
            Assert.True(store.TryRead(mapping.TaskId, mapping.CorrelationId, repository,
                runBinding.RunId, runBinding.RunAttempt, out var staged));
            Assert.NotNull(staged);
            Assert.Equal(accepted.PacketSha256, staged.PacketSha256);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(staged.PacketBytes)).ToLowerInvariant(), staged.PacketSha256);
            Assert.NotEmpty(staged.PacketBytes);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static byte[] CreateProvenanceArchive(string provenanceJson)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("workflow-provenance.json", CompressionLevel.Optimal);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false, true));
            writer.Write(provenanceJson);
        }
        return memory.ToArray();
    }

    private sealed class StaticCredentialProvider : IGitHubActionsReadCredentialProvider
    {
        public ValueTask<string?> GetTokenAsync(string repository, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>("test-read-token");
    }

    private sealed class StubGitHubHandler(
        string runJson, string jobsJson, string eventSha, CiWorkflowObserverProfile profile,
        byte[]? provenanceArchive = null) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var payload = path.EndsWith("/actions/runs", StringComparison.Ordinal)
                ? runJson
                : path.EndsWith("/attempts/2/jobs", StringComparison.Ordinal)
                    ? jobsJson
                    : path.EndsWith("/actions/runs/42/artifacts", StringComparison.Ordinal)
                        ? ArtifactListing()
                        : path.EndsWith("/actions/artifacts/7", StringComparison.Ordinal)
                            ? ArtifactDetail(7, profile.ProvenanceArtifactName(42, 2))
                            : path.EndsWith("/actions/artifacts/8", StringComparison.Ordinal)
                                ? ArtifactDetail(8, profile.TestArtifactName(42, 2))
                                : throw new InvalidOperationException("Unexpected GitHub API request: " + path);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }

        private static string ArtifactListing() => """
        {
          "total_count": 2,
          "artifacts": [
            { "id": 7, "name": "ciai-workflow-provenance-2" },
            { "id": 8, "name": "ciai-test-results-2" }
          ]
        }
        """;

        private string ArtifactDetail(long id, string name)
        {
            var size = id == 7 && provenanceArchive is not null ? provenanceArchive.Length : 1;
            var digest = id == 7 && provenanceArchive is not null
                ? "sha256:" + Convert.ToHexString(SHA256.HashData(provenanceArchive)).ToLowerInvariant()
                : "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            return $$"""
        {
          "id": {{id}},
          "name": "{{name}}",
          "size_in_bytes": {{size}},
          "digest": "{{digest}}",
          "expired": false,
          "created_at": "2026-11-27T20:00:00Z",
          "expires_at": "{{DateTimeOffset.UtcNow.AddDays(30):O}}",
          "workflow_run": { "id": 42, "head_sha": "{{eventSha}}" },
          "archive_download_url": "https://api.github.com/repos/TrentBest/Example/actions/artifacts/{{id}}/zip"
        }
        """;
        }
    }
}
