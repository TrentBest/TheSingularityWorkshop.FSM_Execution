using System.Security.Cryptography;
using System.Text;
using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

public enum CiAiWorkflowEvidenceAcceptanceOutcome
{
    Accepted,
    AlreadyApplied
}

public sealed record CiAiWorkflowEvidenceAcceptanceResult(
    CiAiWorkflowEvidenceAcceptanceOutcome Outcome,
    WorkTaskSnapshot Task,
    WorkTaskRepairAttempt Attempt,
    CiWorkflowEvidencePacket Packet,
    CiAiWorkflowEvidencePacketReceiptAppendOutcome ReceiptOutcome,
    WorkTaskRepairAttemptAppendOutcome AttemptOutcome);

/// <summary>
/// Joins the producer-owned V1 packet parser, exact-byte receipt journal, repair-attempt
/// journal, and FSM_API-backed persistent task coordinator into one evidence acceptance seam.
/// Provider retrieval and workflow-byte trust evaluation remain responsibilities of the
/// authenticated host and must be freshly supplied for each call.
/// </summary>
public sealed class ExecutionCiAiWorkflowEvidenceAcceptanceService
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly JsonlCiAiWorkflowEvidencePacketReceiptStore _receipts;
    private readonly JsonlWorkTaskRepairAttemptJournal _attempts;
    private readonly PersistentWorkTaskCoordinator _tasks;
    private readonly TimeSpan _maximumDuration;

    public ExecutionCiAiWorkflowEvidenceAcceptanceService(
        JsonlCiAiWorkflowEvidencePacketReceiptStore receipts,
        JsonlWorkTaskRepairAttemptJournal attempts,
        PersistentWorkTaskCoordinator tasks,
        TimeSpan maximumDuration)
    {
        _receipts = receipts ?? throw new ArgumentNullException(nameof(receipts));
        _attempts = attempts ?? throw new ArgumentNullException(nameof(attempts));
        _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));
        if (maximumDuration <= TimeSpan.Zero || maximumDuration > TimeSpan.FromHours(24))
            throw new ArgumentOutOfRangeException(nameof(maximumDuration));
        _maximumDuration = maximumDuration;
    }

    /// <summary>
    /// Validates the canonical packet before staging, durably stages its exact bytes, reloads
    /// through the durable receipt and current host trust/check policy, appends the repair
    /// attempt, then applies the evidence-derived decision to the persistent FSM_API task.
    /// The append-before-decision window is retryable: a duplicate attempt is accepted only
    /// while the task remains in its matching validation state.
    /// </summary>
    public CiAiWorkflowEvidenceAcceptanceResult Accept(
        CiAiRequestTaskMappingSnapshot dispatch,
        ReadOnlyMemory<byte> packetBytes,
        CiWorkflowDefinitionTrustDecision trustDecision,
        IEnumerable<CiWorkflowRequiredCheckBinding> expectedRequiredChecks,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(trustDecision);
        ArgumentNullException.ThrowIfNull(expectedRequiredChecks);
        if (now == default)
            throw new ArgumentException("A current host observation time is required.", nameof(now));

        var mapping = dispatch.Mapping.Validate();
        var binding = dispatch.RunBinding ?? throw new InvalidOperationException(
            "Workflow evidence cannot be accepted before an exact provider run is independently bound.");
        if (dispatch.Cancelled || now < mapping.CreatedAt || now > mapping.ExpiresAt ||
            binding.BoundAt > now)
            throw new InvalidOperationException("The dispatch is cancelled, expired, or not yet actionable.");
        binding.ValidateAgainst(mapping);

        var checks = expectedRequiredChecks.ToArray();
        var bytes = packetBytes.ToArray();
        if (bytes.Length is 0 or > JsonlCiAiWorkflowEvidencePacketReceiptStore.MaximumPacketBytes)
            throw new InvalidDataException("Workflow-evidence packet is empty or exceeds the bounded receipt size.");
        var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var packet = CiWorkflowEvidencePacket.FromJson(
            StrictUtf8.GetString(bytes), mapping.Repository, binding.RunId, binding.RunAttempt,
            digest, trustDecision, expectedRequiredChecks: checks);
        ValidatePacketAgainstDispatch(packet, mapping, binding);

        var task = _tasks.GetSnapshot(mapping.TaskId);
        if (task.Request.TaskId != mapping.TaskId ||
            task.Request.CorrelationId != mapping.CorrelationId ||
            !string.Equals(task.Request.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The persistent task does not match the exact CiAi dispatch identity.");
        if (task.Events.Count == 0)
            throw new InvalidOperationException("The persistent task has no durable start event.");
        var taskStartedAt = task.Events[0].OccurredAt;
        var branch = mapping.CandidateRef["refs/heads/".Length..];
        var attempt = new WorkTaskRepairAttempt(
            WorkTaskRepairAttempt.CurrentSchemaVersion,
            mapping.TaskId, mapping.CorrelationId, mapping.Repository, branch, mapping.WorkflowPath,
            taskStartedAt, task.Attempt, mapping.CandidateSha, binding.RunId, binding.RunAttempt,
            digest, packet.EvidenceComplete, packet.IsSuccessful, packet.HasActionableDiagnostics,
            packet.DiagnosticsFingerprint, packet.StartedAt, packet.ObservedAt).Validate();

        if (now < attempt.ObservedAt)
            throw new InvalidOperationException("Host acceptance time precedes the provider evidence observation.");

        // Every delivery, including one whose task decision is already durable, must prove
        // that the exact packet receipt still exists and passes the current host trust/check policy.
        var receiptOutcome = _receipts.Stage(dispatch, attempt, bytes, now);
        if (receiptOutcome is CiAiWorkflowEvidencePacketReceiptAppendOutcome.Conflict)
            throw new InvalidDataException("A different packet is already staged for this dispatch attempt or provider run.");
        var validatedPacket = _receipts.LoadValidated(dispatch, attempt, trustDecision, checks);
        if (!validatedPacket.WorkflowDefinitionTrusted)
            throw new InvalidDataException(
                "The staged workflow-evidence packet is not trusted under the current host workflow policy.");

        var attemptOutcome = _attempts.Append(attempt);
        if (attemptOutcome is not (WorkTaskRepairAttemptAppendOutcome.Appended or WorkTaskRepairAttemptAppendOutcome.Duplicate))
            throw new InvalidDataException($"Repair-attempt journal rejected the evidence attempt: {attemptOutcome}.");

        var applied = task.Events.LastOrDefault(item =>
            item.CiRunId == attempt.CiRunId &&
            item.CiRunAttempt == attempt.CiRunAttempt &&
            string.Equals(item.EvidencePayloadSha256, attempt.EvidencePayloadSha256,
                StringComparison.OrdinalIgnoreCase));
        if (applied is not null)
            return new(CiAiWorkflowEvidenceAcceptanceOutcome.AlreadyApplied, task, attempt, packet,
                receiptOutcome, attemptOutcome);

        if (task.Status is not (WorkTaskStatus.Validating or WorkTaskStatus.CodeRed) ||
            task.Lease is null || task.Attempt != attempt.AttemptNumber)
            throw new InvalidOperationException("The task is not in the matching leased validation state for this evidence attempt.");

        var expectation = new WorkTaskRepairEvidenceExpectation(
            mapping.TaskId, mapping.CorrelationId, mapping.Repository, branch,
            mapping.WorkflowPath, mapping.CandidateSha, taskStartedAt,
            binding.RunId, binding.RunAttempt);
        var updated = _tasks.ApplyRepairDecision(
            mapping.TaskId, task.Lease.LeaseId, attempt, expectation, _maximumDuration, now);

        return new(CiAiWorkflowEvidenceAcceptanceOutcome.Accepted, updated, attempt, packet,
            receiptOutcome, attemptOutcome);
    }

    private static void ValidatePacketAgainstDispatch(
        CiWorkflowEvidencePacket packet,
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding)
    {
        if (!string.Equals(packet.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            packet.WorkflowPath != mapping.WorkflowPath ||
            packet.RunId != binding.RunId || packet.RunAttempt != binding.RunAttempt ||
            !string.Equals(packet.Provenance.WorkflowRef,
                $"{mapping.Repository}/{mapping.WorkflowPath}@{binding.WorkflowRef}", StringComparison.Ordinal) ||
            !string.Equals(packet.Provenance.WorkflowSha, binding.WorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.CandidateRef, mapping.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(packet.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Canonical CiAi V1 packet provenance does not match the persisted exact dispatch and run binding.");
    }
}
