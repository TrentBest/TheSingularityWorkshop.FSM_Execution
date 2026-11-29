using System.Net;
using System.Text;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.CiAi;
using Xunit;

namespace Execution.Workflow.Tests;

public sealed class GitHubActionsCiAiDispatchHostObservationProviderTests
{
    private const string WorkflowSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string CandidateSha = "cccccccccccccccccccccccccccccccccccccccc";
    private const string OtherSha = "dddddddddddddddddddddddddddddddddddddddd";

    [Fact]
    public async Task ObservesExactProtectedWorkflowCandidateAndCompletedSourceRun()
    {
        var handler = new StubHandler(
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + WorkflowSha + "\"}}"),
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + CandidateSha + "\"}}"),
            Json(HttpStatusCode.OK, """
                {
                  "id": 12345,
                  "run_attempt": 2,
                  "status": "completed",
                  "path": ".github/workflows/ci.yml@refs/heads/development",
                  "repository": { "full_name": "TrentBest/Example" }
                }
                """));
        using var client = new HttpClient(handler);
        var provider = new GitHubActionsCiAiDispatchHostObservationProvider(
            client,
            new StaticReadCredentialProvider(),
            new StaticWorkflowReader(Encoding.UTF8.GetBytes("""
                name: candidate validation
                on:
                  push:
                    branches: [development]
                  workflow_dispatch:
                    inputs:
                      candidate_sha:
                        required: true
                jobs:
                  build:
                    runs-on: ubuntu-latest
                """)));

        var observation = await provider.ObserveAsync(Subject(), CancellationToken.None);

        Assert.Equal("TrentBest/Example", observation.Repository);
        Assert.Equal(".github/workflows/ci.yml", observation.WorkflowPath);
        Assert.Equal("refs/heads/development", observation.WorkflowDefinitionRef);
        Assert.Equal(WorkflowSha, observation.WorkflowDefinitionSha);
        Assert.Equal("refs/heads/feature/candidate", observation.CandidateRef);
        Assert.Equal(CandidateSha, observation.CandidateSha);
        Assert.Equal(12345, observation.SourceRunId);
        Assert.Equal(2, observation.SourceRunAttempt);
        Assert.True(observation.WorkflowDispatchEnabled);
        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("Bearer host-read-token", request.Authorization);
            Assert.StartsWith("https://api.github.com/repos/TrentBest/Example/", request.Uri.AbsoluteUri);
        });
    }

    [Fact]
    public async Task RejectsCandidateBranchMovementBeforeReadingSourceRun()
    {
        var handler = new StubHandler(
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + WorkflowSha + "\"}}"),
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + OtherSha + "\"}}"));
        using var client = new HttpClient(handler);
        var provider = new GitHubActionsCiAiDispatchHostObservationProvider(
            client, new StaticReadCredentialProvider(),
            new StaticWorkflowReader(Encoding.UTF8.GetBytes("on:\n  workflow_dispatch:\n")));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await provider.ObserveAsync(Subject(), CancellationToken.None));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task RejectsSourceRunFromDifferentAttemptOrIncompleteState()
    {
        var handler = new StubHandler(
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + WorkflowSha + "\"}}"),
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + CandidateSha + "\"}}"),
            Json(HttpStatusCode.OK, """
                {
                  "id": 12345,
                  "run_attempt": 1,
                  "status": "completed",
                  "path": ".github/workflows/ci.yml@refs/heads/development",
                  "repository": { "full_name": "TrentBest/Example" }
                }
                """));
        using var client = new HttpClient(handler);
        var provider = new GitHubActionsCiAiDispatchHostObservationProvider(
            client, new StaticReadCredentialProvider(),
            new StaticWorkflowReader(Encoding.UTF8.GetBytes("on:\n  workflow_dispatch:\n")));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await provider.ObserveAsync(Subject(), CancellationToken.None));
    }

    [Fact]
    public async Task ReportsWorkflowWithoutDispatchTriggerAsDisabled()
    {
        var handler = new StubHandler(
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + WorkflowSha + "\"}}"),
            Json(HttpStatusCode.OK, "{\"object\":{\"type\":\"commit\",\"sha\":\"" + CandidateSha + "\"}}"),
            Json(HttpStatusCode.OK, """
                {
                  "id": 12345,
                  "run_attempt": 2,
                  "status": "completed",
                  "path": ".github/workflows/ci.yml@refs/heads/development",
                  "repository": { "full_name": "TrentBest/Example" }
                }
                """));
        using var client = new HttpClient(handler);
        var provider = new GitHubActionsCiAiDispatchHostObservationProvider(
            client, new StaticReadCredentialProvider(),
            new StaticWorkflowReader(Encoding.UTF8.GetBytes("""
                name: push only
                on:
                  push:
                    branches: [development]
                jobs:
                  build:
                    runs-on: ubuntu-latest
                """)));

        var observation = await provider.ObserveAsync(Subject(), CancellationToken.None);
        Assert.False(observation.WorkflowDispatchEnabled);
    }

    private static CiWorkflowDispatchAuthorizationSubject Subject() => new(
        "request-17",
        new string('a', 64),
        "TrentBest/Example",
        ".github/workflows/ci.yml",
        "refs/heads/development",
        WorkflowSha,
        "refs/heads/feature/candidate",
        CandidateSha,
        12345,
        2,
        2,
        DateTimeOffset.UtcNow.AddMinutes(-5),
        DateTimeOffset.UtcNow.AddMinutes(10));

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StaticReadCredentialProvider : IGitHubActionsReadCredentialProvider
    {
        public ValueTask<string?> GetTokenAsync(string repository, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>("host-read-token");
    }

    private sealed class StaticWorkflowReader(byte[] bytes) : IGitHubActionsWorkflowDefinitionReader
    {
        public Task<ReadOnlyMemory<byte>> ReadAsync(
            string repository, string workflowPath, string commitSha,
            CancellationToken cancellationToken = default)
            => Task.FromResult<ReadOnlyMemory<byte>>(bytes);
    }

    private sealed record RequestSnapshot(Uri Uri, string? Authorization);

    private sealed class StubHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public List<RequestSnapshot> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new RequestSnapshot(request.RequestUri!, request.Headers.Authorization?.ToString()));
            if (_responses.Count == 0)
                throw new InvalidOperationException("Unexpected additional GitHub API request.");
            return Task.FromResult(_responses.Dequeue());
        }
    }
}
