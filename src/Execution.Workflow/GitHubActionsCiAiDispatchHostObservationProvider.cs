using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Re-observes the protected workflow ref, candidate branch, and originating run directly from
/// GitHub immediately before authorization. It never derives provider facts from the request,
/// authorization record, model output, or CI evidence packet.
/// </summary>
public sealed class GitHubActionsCiAiDispatchHostObservationProvider
    : IExecutionCiAiDispatchHostObservationProvider
{
    private const int MaximumJsonBytes = 64 * 1024;
    private readonly HttpClient _httpClient;
    private readonly IGitHubActionsReadCredentialProvider _credentials;
    private readonly IGitHubActionsWorkflowDefinitionReader _workflowReader;
    private readonly TimeProvider _timeProvider;

    public GitHubActionsCiAiDispatchHostObservationProvider(
        HttpClient httpClient,
        IGitHubActionsReadCredentialProvider credentials,
        IGitHubActionsWorkflowDefinitionReader workflowReader,
        TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _workflowReader = workflowReader ?? throw new ArgumentNullException(nameof(workflowReader));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<CiWorkflowDispatchHostObservation> ObserveAsync(
        CiWorkflowDispatchAuthorizationSubject subject,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ValidateSubject(subject);

        var token = await _credentials.GetTokenAsync(subject.Repository, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token) || token.Length > 8192 ||
            token.Any(char.IsControl) || token.Any(char.IsWhiteSpace))
            throw new UnauthorizedAccessException("GitHub provider observation requires a valid host-managed read token.");

        var observedAt = _timeProvider.GetUtcNow();
        var (owner, repositoryName) = SplitRepository(subject.Repository);
        var protectedBranch = subject.WorkflowDefinitionRef["refs/heads/".Length..];
        var candidateBranch = subject.CandidateRef["refs/heads/".Length..];

        var protectedRefSha = await ReadBranchShaAsync(
            owner, repositoryName, protectedBranch, token, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(protectedRefSha, subject.WorkflowDefinitionSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Protected development ref no longer points at the authorized workflow-definition SHA.");

        var candidateRefSha = await ReadBranchShaAsync(
            owner, repositoryName, candidateBranch, token, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(candidateRefSha, subject.CandidateSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Candidate branch no longer points at the authorized candidate SHA.");

        await VerifySourceRunAsync(
            owner, repositoryName, subject, token, cancellationToken).ConfigureAwait(false);

        var workflowBytes = await _workflowReader.ReadAsync(
            subject.Repository, subject.WorkflowPath, subject.WorkflowDefinitionSha, cancellationToken)
            .ConfigureAwait(false);
        var dispatchEnabled = HasWorkflowDispatchTrigger(workflowBytes);

        return new CiWorkflowDispatchHostObservation(
            subject.Repository,
            subject.WorkflowPath,
            subject.WorkflowDefinitionRef,
            subject.WorkflowDefinitionSha,
            subject.CandidateRef,
            subject.CandidateSha,
            subject.SourceRunId,
            subject.SourceRunAttempt,
            dispatchEnabled,
            observedAt);
    }

    private async Task<string> ReadBranchShaAsync(
        string owner,
        string repository,
        string branch,
        string token,
        CancellationToken cancellationToken)
    {
        var encodedBranch = string.Join("/", branch.Split('/').Select(Uri.EscapeDataString));
        var uri = new Uri(
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/" +
            $"{Uri.EscapeDataString(repository)}/git/ref/heads/{encodedBranch}");
        using var request = CreateRequest(uri, token);
        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var root = await ReadJsonObjectAsync(response, cancellationToken).ConfigureAwait(false);

        if (!root.TryGetProperty("object", out var gitObject) ||
            gitObject.ValueKind != JsonValueKind.Object ||
            !gitObject.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String || type.GetString() != "commit" ||
            !gitObject.TryGetProperty("sha", out var sha) ||
            sha.ValueKind != JsonValueKind.String || !IsSha(sha.GetString()))
            throw new InvalidDataException("GitHub branch observation did not return a full commit SHA.");

        return sha.GetString()!;
    }

    private async Task VerifySourceRunAsync(
        string owner,
        string repository,
        CiWorkflowDispatchAuthorizationSubject subject,
        string token,
        CancellationToken cancellationToken)
    {
        var uri = new Uri(
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/" +
            $"{Uri.EscapeDataString(repository)}/actions/runs/{subject.SourceRunId.ToString(CultureInfo.InvariantCulture)}");
        using var request = CreateRequest(uri, token);
        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var root = await ReadJsonObjectAsync(response, cancellationToken).ConfigureAwait(false);

        if (!root.TryGetProperty("id", out var id) || !id.TryGetInt64(out var runId) ||
            runId != subject.SourceRunId ||
            !root.TryGetProperty("run_attempt", out var attempt) ||
            !attempt.TryGetInt32(out var runAttempt) || runAttempt != subject.SourceRunAttempt ||
            !root.TryGetProperty("status", out var status) ||
            status.ValueKind != JsonValueKind.String || status.GetString() != "completed" ||
            !root.TryGetProperty("repository", out var runRepository) ||
            runRepository.ValueKind != JsonValueKind.Object ||
            !runRepository.TryGetProperty("full_name", out var fullName) ||
            fullName.ValueKind != JsonValueKind.String ||
            !string.Equals(fullName.GetString(), subject.Repository, StringComparison.OrdinalIgnoreCase) ||
            !root.TryGetProperty("path", out var path) ||
            path.ValueKind != JsonValueKind.String ||
            !WorkflowPathMatches(path.GetString(), subject.WorkflowPath))
            throw new UnauthorizedAccessException("Source workflow run is missing, incomplete, or does not match the authorized repository, workflow, and attempt.");
    }

    private static HttpRequestMessage CreateRequest(Uri uri, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("TheSingularityWorkshop-Execution/1.0");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task<JsonElement> ReadJsonObjectAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"GitHub provider observation returned HTTP {(int)response.StatusCode}.");

        if (response.Content.Headers.ContentLength is long length &&
            length is <= 0 or > MaximumJsonBytes)
            throw new InvalidDataException("GitHub provider observation response is empty or oversized.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > MaximumJsonBytes)
                throw new InvalidDataException("GitHub provider observation response exceeds its size bound.");
            buffer.Write(chunk, 0, read);
        }

        using var document = JsonDocument.Parse(buffer.ToArray());
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("GitHub provider observation response must be a JSON object.");
        return document.RootElement.Clone();
    }

    private static bool HasWorkflowDispatchTrigger(ReadOnlyMemory<byte> workflowBytes)
    {
        string yaml;
        try
        {
            yaml = new UTF8Encoding(false, true).GetString(workflowBytes.Span);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("Trusted workflow definition is not valid UTF-8.", exception);
        }

        if (yaml.Length == 0 || yaml.Length > GitHubActionsWorkflowDefinitionReader.MaximumWorkflowDefinitionBytes)
            throw new InvalidDataException("Trusted workflow definition is empty or oversized.");

        var inOnBlock = false;
        foreach (var rawLine in yaml.Split('\n'))
        {
            if (rawLine.Contains('\t'))
                return false;
            var withoutComment = rawLine.Split('#', 2)[0];
            if (string.IsNullOrWhiteSpace(withoutComment))
                continue;
            var indentation = withoutComment.TakeWhile(character => character == ' ').Count();
            var content = withoutComment.Trim();

            if (indentation == 0)
            {
                inOnBlock = content is "on:" or "\"on\":" or "'on':";
                if (content.StartsWith("on:", StringComparison.Ordinal) ||
                    content.StartsWith("\"on\":", StringComparison.Ordinal) ||
                    content.StartsWith("'on':", StringComparison.Ordinal))
                {
                    var inline = content[(content.IndexOf(':') + 1)..];
                    if (inline.StartsWith(" [", StringComparison.Ordinal) ||
                        inline.StartsWith("[", StringComparison.Ordinal) ||
                        inline.StartsWith(" {", StringComparison.Ordinal) ||
                        inline.StartsWith("{", StringComparison.Ordinal))
                        return inline.Contains("workflow_dispatch", StringComparison.Ordinal);
                }
                continue;
            }

            if (inOnBlock && Regex.IsMatch(content, @"^workflow_dispatch\s*:", RegexOptions.CultureInvariant))
                return true;
        }

        return false;
    }

    private static bool WorkflowPathMatches(string? observedPath, string expectedPath)
    {
        if (string.IsNullOrWhiteSpace(observedPath))
            return false;
        var at = observedPath.IndexOf('@');
        var path = at < 0 ? observedPath : observedPath[..at];
        return string.Equals(path, expectedPath, StringComparison.Ordinal);
    }

    private static void ValidateSubject(CiWorkflowDispatchAuthorizationSubject subject)
    {
        if (!IsCanonicalRepository(subject.Repository) ||
            !string.Equals(subject.WorkflowDefinitionRef, "refs/heads/development", StringComparison.Ordinal) ||
            !IsSafeWorkflowPath(subject.WorkflowPath) ||
            !IsSha(subject.WorkflowDefinitionSha) ||
            !IsCandidateRef(subject.CandidateRef) ||
            !IsSha(subject.CandidateSha) ||
            subject.SourceRunId <= 0 || subject.SourceRunAttempt <= 0)
            throw new ArgumentException("Dispatch observation subject is incomplete or outside the trusted repository/ref/SHA contract.", nameof(subject));
    }

    private static bool IsCanonicalRepository(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 201)
            return false;
        var parts = value.Split('/');
        return parts.Length == 2 && parts.All(part =>
            part.Length is > 0 and <= 100 &&
            part is not "." and not ".." &&
            part.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'));
    }

    private static bool IsSafeWorkflowPath(string? value)
        => value is { Length: <= 512 } &&
            value.StartsWith(".github/workflows/", StringComparison.Ordinal) &&
            (value.EndsWith(".yml", StringComparison.Ordinal) || value.EndsWith(".yaml", StringComparison.Ordinal)) &&
            !value.Contains("..", StringComparison.Ordinal) &&
            !value.Contains('\\') &&
            !value.Any(char.IsControl) &&
            !value.Any(char.IsWhiteSpace);

    private static bool IsCandidateRef(string? value)
        => value is { Length: > 11 and <= 300 } &&
            value.StartsWith("refs/heads/", StringComparison.Ordinal) &&
            value != "refs/heads/development" &&
            value != "refs/heads/master" &&
            !value.Contains("..", StringComparison.Ordinal) &&
            !value.Contains('\\') &&
            !value.Any(char.IsControl) &&
            !value.Any(char.IsWhiteSpace);

    private static bool IsSha(string? value)
        => value is { Length: 40 } && value.All(Uri.IsHexDigit);

    private static (string Owner, string Repository) SplitRepository(string repository)
    {
        var parts = repository.Split('/');
        return (parts[0], parts[1]);
    }
}
