using TheSingularityWorkshop.CiAi;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Couples coordinator mutations to the local journal. If a journal write fails after
/// an in-memory mutation, this adapter permanently fails closed for the process; callers
/// must restart and restore from the journal before accepting more work.
/// </summary>
public sealed class PersistentWorkTaskCoordinator
{
    private readonly object _gate = new();
    private readonly WorkTaskCoordinator _coordinator;
    private readonly JsonlWorkTaskStore _store;
    private readonly JsonlWorkTaskRepairAttemptJournal? _repairAttemptJournal;
    private readonly JsonlCiAiRequestTaskMappingJournal? _requestMappingJournal;
    private Exception? _persistenceFailure;

    public PersistentWorkTaskCoordinator(JsonlWorkTaskStore store,
        JsonlWorkTaskRepairAttemptJournal? repairAttemptJournal = null,
        ICodeRedRecoveryReceiptVerifier? recoveryReceiptVerifier = null,
        JsonlCiAiRequestTaskMappingJournal? requestMappingJournal = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _repairAttemptJournal = repairAttemptJournal;
        _requestMappingJournal = requestMappingJournal;
        _coordinator = new WorkTaskCoordinator(recoveryReceiptVerifier);
        foreach (var snapshot in _store.GetAll())
            _coordinator.Restore(snapshot);
    }

    public WorkTaskSnapshot Submit(WorkTaskRequest request)
    {
        lock (_gate)
        {
            EnsureHealthy();
            var snapshot = _coordinator.Submit(request);
            return Persist(snapshot, create: true);
        }
    }

    public WorkTaskSnapshot Claim(string taskId, string agentId, TimeSpan leaseDuration, DateTimeOffset now)
    {
        lock (_gate)
        {
            EnsureHealthy();
            var snapshot = _coordinator.Claim(taskId, agentId, leaseDuration, now);
            return Persist(snapshot);
        }
    }

    public WorkTaskSnapshot Transition(string taskId, Guid leaseId, WorkTaskStatus next,
        DateTimeOffset now, string reason)
    {
        lock (_gate)
        {
            EnsureHealthy();
            var snapshot = _coordinator.Transition(taskId, leaseId, next, now, reason);
            return Persist(snapshot);
        }
    }

    /// <summary>Verifies and durably records a host-approved CODE RED recovery.</summary>
    public WorkTaskSnapshot RecoverFromCodeRed(string taskId, Guid leaseId,
        CodeRedIncident incident, CodeRedRecoveryApprovalReceipt receipt,
        DateTimeOffset now, string reason)
    {
        lock (_gate)
        {
            EnsureHealthy();
            var snapshot = _coordinator.RecoverFromCodeRed(taskId, leaseId, incident, receipt, now, reason);
            return Persist(snapshot);
        }
    }

    /// <summary>
    /// Applies a repair decision using only the exact attempt history recovered from the
    /// durable append-only attempt journal. Caller-supplied history is deliberately not accepted.
    /// </summary>
    public WorkTaskSnapshot ApplyRepairDecision(string taskId, Guid leaseId,
        WorkTaskRepairAttempt currentAttempt, WorkTaskRepairEvidenceExpectation expectation,
        TimeSpan maximumDuration, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(currentAttempt);
        lock (_gate)
        {
            EnsureHealthy();
            var journal = _repairAttemptJournal ?? throw new InvalidOperationException(
                "A durable repair-attempt journal is required before applying a persistent repair decision.");
            return journal.ExecuteWithAttempts(taskId, history =>
            {
                if (history.Count == 0 || history[^1] != currentAttempt ||
                    currentAttempt.TaskId != taskId)
                    throw new InvalidOperationException(
                        "The current CI attempt must exactly match the latest durable attempt-journal record for this task.");
                var previousAttempts = history.Take(history.Count - 1).ToArray();
                var snapshot = _coordinator.ApplyRepairDecision(taskId, leaseId, previousAttempts,
                    currentAttempt, expectation, maximumDuration, now);
                return Persist(snapshot);
            });
        }
    }

    /// <summary>
    /// Consumes a verified CiAi report, appends its exact attempt idempotently, and applies
    /// the existing Execution lifecycle policy using only CiAi's versioned verdict.
    /// </summary>
    public WorkTaskSnapshot ApplyAcceptedWorkflowEvidence(
            string taskId,
            Guid leaseId,
            string requestId,
            ExecutionAcceptedCiAiWorkflowEvidence acceptedEvidence,
            JsonlCiAiWorkflowEvidencePacketStore packetStore,
            TimeSpan maximumDuration,
            DateTimeOffset now)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
            ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
            ArgumentNullException.ThrowIfNull(acceptedEvidence);
            ArgumentNullException.ThrowIfNull(packetStore);
            lock (_gate)
            {
                EnsureHealthy();
                var journal = _repairAttemptJournal ?? throw new InvalidOperationException(
                    "A durable repair-attempt journal is required before accepted workflow evidence can change task state.");
                var mappingJournal = _requestMappingJournal ?? throw new InvalidOperationException(
                    "The persistent request-mapping journal is required before accepted workflow evidence can change task state.");
                var task = _coordinator.GetSnapshot(taskId);
                var request = mappingJournal.GetActionable(requestId, now);
    
                var mapping = request.Mapping.Validate();
                var runBinding = request.RunBinding
                    ?? throw new UnauthorizedAccessException("Accepted workflow evidence requires a persisted exact-run binding.");
                runBinding.ValidateAgainst(mapping);
                if (!string.Equals(mapping.TaskId, taskId, StringComparison.Ordinal) ||
                    !string.Equals(mapping.CorrelationId, task.Request.CorrelationId, StringComparison.Ordinal) ||
                    !string.Equals(mapping.Repository, task.Request.Repository, StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException("Persisted CiAi dispatch intent does not identify this Execution task.");
    
                if (mapping.JobKey is null ||
                    string.IsNullOrWhiteSpace(acceptedEvidence.PacketSha256) ||
                    acceptedEvidence.PacketSha256.Length != 64 ||
                    !acceptedEvidence.PacketSha256.All(Uri.IsHexDigit) ||
                    !packetStore.TryRead(taskId, mapping.CorrelationId, mapping.Repository,
                        runBinding.RunId, runBinding.RunAttempt, out var stagedPacket) ||
                    stagedPacket is null ||
                    !string.Equals(stagedPacket.PacketSha256, acceptedEvidence.PacketSha256, StringComparison.Ordinal) ||
                    !string.Equals(stagedPacket.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException("The exact accepted V1 packet is not present in the durable packet store.");
    
                var packet = acceptedEvidence.Packet
                    ?? throw new InvalidDataException("Accepted workflow evidence has no canonical packet.");
                var stagedPacketJson = new System.Text.UTF8Encoding(false, true).GetString(stagedPacket.PacketBytes);
                var reloadedPacket = CiWorkflowEvidencePacket.FromJson(
                    stagedPacketJson, mapping.Repository, runBinding.RunId, runBinding.RunAttempt,
                    stagedPacket.PacketSha256,
                    new[] { new CiWorkflowRequiredCheckBinding(mapping.JobKey, mapping.JobName) },
                    workflowDefinitionTrusted: packet.WorkflowDefinitionTrusted);
                if (!string.Equals(reloadedPacket.ToJson(indented: false), packet.ToJson(indented: false), StringComparison.Ordinal))
                    throw new UnauthorizedAccessException("The accepted packet object does not match the exact durably staged V1 packet bytes.");
    
                if (packet.Schema != CiWorkflowEvidencePacket.CurrentSchema ||
                    acceptedEvidence.PacketSha256.Length != 64 ||
                    !string.Equals(acceptedEvidence.PacketSha256, acceptedEvidence.PacketSha256.ToLowerInvariant(), StringComparison.Ordinal) ||
                    !string.Equals(acceptedEvidence.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
                    acceptedEvidence.RunId != runBinding.RunId ||
                    acceptedEvidence.RunAttempt != runBinding.RunAttempt ||
                    acceptedEvidence.WorkflowPath != mapping.WorkflowPath ||
                    acceptedEvidence.CandidateRef != mapping.CandidateRef ||
                    !string.Equals(acceptedEvidence.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
                    acceptedEvidence.WorkflowRef != mapping.Repository + "/" + mapping.WorkflowPath + "@" + mapping.TrustedWorkflowRef ||
                    !string.Equals(acceptedEvidence.WorkflowSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
                    acceptedEvidence.EventName != runBinding.Event ||
                    acceptedEvidence.EventRef != mapping.TrustedWorkflowRef ||
                    !string.Equals(acceptedEvidence.EventSha, runBinding.EventSha ?? mapping.TrustedEventSha ?? mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException("Accepted V1 evidence does not match the persisted dispatch and exact-run identities.");
    
                const string branchPrefix = "refs/heads/";
                if (!mapping.CandidateRef.StartsWith(branchPrefix, StringComparison.Ordinal) ||
                    mapping.CandidateRef.Length == branchPrefix.Length)
                    throw new UnauthorizedAccessException("Persisted candidate ref is not an isolated branch ref.");
                var branch = mapping.CandidateRef[branchPrefix.Length..];
                if (branch is "master" or "development" || branch.StartsWith('/') ||
                    branch.Contains('\\') || branch.Split('/').Any(part =>
                        part.Length == 0 || part is "." or ".."))
                    throw new UnauthorizedAccessException("Persisted candidate ref does not identify an isolated feature branch.");
    
                if (task.Events.Count == 0 || task.Events[0].Current != WorkTaskStatus.Claimed)
                    throw new InvalidOperationException("Task has no persisted claim event to anchor its lifecycle start.");
                var taskStartedAt = task.Events[0].OccurredAt;
                var validationEvent = task.Events.LastOrDefault(item => item.Current == WorkTaskStatus.Validating)
                    ?? throw new InvalidOperationException("Task has no persisted validation-attempt event.");
                if (task.Attempt < 1 || validationEvent.OccurredAt < taskStartedAt ||
                    packet.StartedAt < validationEvent.OccurredAt || packet.ObservedAt < packet.StartedAt ||
                    now < packet.ObservedAt)
                    throw new InvalidOperationException("Accepted evidence is not bound to the current persisted validation lifecycle.");
    
                var attempt = new WorkTaskRepairAttempt(
                    WorkTaskRepairAttempt.CurrentSchemaVersion,
                    taskId,
                    task.Request.CorrelationId,
                    task.Request.Repository,
                    branch,
                    mapping.WorkflowPath,
                    taskStartedAt,
                    task.Attempt,
                    packet.CandidateSha,
                    packet.RunId,
                    packet.RunAttempt,
                    acceptedEvidence.PacketSha256,
                    packet.EvidenceComplete && packet.WorkflowDefinitionTrusted && packet.CheckoutVerified,
                    packet.IsSuccessful,
                    packet.HasActionableDiagnostics,
                    packet.DiagnosticsFingerprint,
                    packet.StartedAt,
                    packet.ObservedAt)
                {
                    EvidenceSchema = packet.Schema
                }.Validate();
    
                // A redelivery after a successful task-state append is a read-only success, but only
                // when both the exact attempt journal record and the task event agree byte-for-byte.
                var priorEvent = task.Events.LastOrDefault(item =>
                    item.CiRunId == attempt.CiRunId && item.CiRunAttempt == attempt.CiRunAttempt);
                if (priorEvent is not null)
                {
                    var recorded = journal.GetAttempts(taskId).SingleOrDefault(item =>
                        item.AttemptNumber == attempt.AttemptNumber);
                    if (recorded != attempt ||
                        priorEvent.EvidenceSchema != attempt.EvidenceSchema ||
                        priorEvent.EvidencePayloadSha256 != attempt.EvidencePayloadSha256 ||
                        !string.Equals(priorEvent.CandidateSha, attempt.CandidateSha, StringComparison.OrdinalIgnoreCase))
                        throw new UnauthorizedAccessException("A prior lifecycle event conflicts with the redelivered V1 evidence.");
                    return task;
                }
    
                if (now == default || task.Lease is not { } lease ||
                    lease.LeaseId != leaseId || lease.ExpiresAt <= now)
                    throw new UnauthorizedAccessException("A current, unexpired task lease is required to apply new accepted workflow evidence.");
                if (task.Status is not (WorkTaskStatus.Validating or WorkTaskStatus.CodeRed))
                    throw new InvalidOperationException("New accepted evidence can be applied only while the task is validating or under CODE RED review.");
    
                var append = journal.Append(attempt);
                if (append is WorkTaskRepairAttemptAppendOutcome.Conflict or WorkTaskRepairAttemptAppendOutcome.OutOfOrder)
                    throw new InvalidDataException("Accepted V1 evidence conflicts with or is out of order in the durable repair-attempt journal.");
    
                var expectation = new WorkTaskRepairEvidenceExpectation(
                    taskId,
                    task.Request.CorrelationId,
                    task.Request.Repository,
                    branch,
                    mapping.WorkflowPath,
                    mapping.CandidateSha,
                    taskStartedAt,
                    runBinding.RunId,
                    runBinding.RunAttempt);
                return ApplyRepairDecision(taskId, leaseId, attempt, expectation, maximumDuration, now);
            }
        }

    public CiAiDiagnosticReportContext ConsumeCiAiDiagnosticReport(
        string taskId,
        Guid leaseId,
        ExecutionVerifiedCiAiReportArtifact artifact,
        CiAiHostObservedSourceArtifactBinding? sourceArtifactBinding,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(artifact);
        lock (_gate)
        {
            EnsureHealthy();
            var journal = _repairAttemptJournal ?? throw new InvalidOperationException(
                "A durable authoritative workflow-evidence attempt journal is required before consuming diagnostic reports.");
            var task = _coordinator.GetSnapshot(taskId);
            if (now == default || task.Lease is not { } lease ||
                lease.LeaseId != leaseId || lease.ExpiresAt <= now)
                throw new UnauthorizedAccessException("A current, unexpired task lease is required to consume CiAi diagnostic evidence.");
            if (task.Status != WorkTaskStatus.RepairRequired)
                throw new UnauthorizedAccessException("Diagnostic reports cannot create RepairRequired state; authoritative workflow evidence must do that first.");

            var mapping = artifact.Request.Mapping.Validate();
            var run = artifact.Request.RunBinding
                ?? throw new InvalidOperationException("CiAi report is not bound to an exact GitHub run.");
            if (!string.Equals(mapping.TaskId, taskId, StringComparison.Ordinal) ||
                !string.Equals(mapping.CorrelationId, task.Request.CorrelationId, StringComparison.Ordinal) ||
                !string.Equals(mapping.Repository, task.Request.Repository, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("CiAi diagnostic report mapping identifies a different Execution task.");

            var authoritativeEvent = task.Events.LastOrDefault(item => item.Current == WorkTaskStatus.RepairRequired)
                ?? throw new UnauthorizedAccessException("Task has no authoritative RepairRequired event.");
            if (authoritativeEvent.EvidenceSchema != WorkTaskRepairAttempt.RequiredEvidenceSchema ||
                !string.Equals(authoritativeEvent.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
                authoritativeEvent.CiRunId != run.RunId ||
                authoritativeEvent.CiRunAttempt != run.RunAttempt ||
                string.IsNullOrWhiteSpace(authoritativeEvent.EvidencePayloadSha256))
                throw new UnauthorizedAccessException("The diagnostic report does not match the exact ciai.workflow-evidence task event.");

            var authoritativeAttempt = journal.GetAttempts(taskId).SingleOrDefault(item =>
                item.CiRunId == run.RunId && item.CiRunAttempt == run.RunAttempt);
            if (authoritativeAttempt is null ||
                authoritativeAttempt.EvidenceSchema != WorkTaskRepairAttempt.RequiredEvidenceSchema ||
                !string.Equals(authoritativeAttempt.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(authoritativeAttempt.EvidencePayloadSha256, authoritativeEvent.EvidencePayloadSha256, StringComparison.OrdinalIgnoreCase) ||
                !authoritativeAttempt.EvidenceComplete || authoritativeAttempt.IsSuccessful ||
                !authoritativeAttempt.HasActionableDiagnostics)
                throw new UnauthorizedAccessException("The matching authoritative workflow-evidence v1 attempt is missing, incomplete, successful, or non-actionable.");

            return CiAiTestResultReportConsumer.Consume(artifact, task, sourceArtifactBinding, now);
        }
    }

    public WorkTaskSnapshot GetSnapshot(string taskId)
    {
        lock (_gate)
        {
            EnsureHealthy();
            return _coordinator.GetSnapshot(taskId);
        }
    }

    private WorkTaskSnapshot Persist(WorkTaskSnapshot snapshot, bool create = false)
    {
        try
        {
            return create ? _store.Create(snapshot) : _store.Append(snapshot);
        }
        catch (Exception exception)
        {
            _persistenceFailure = exception;
            throw new InvalidOperationException(
                "Task state changed in memory but could not be durably journaled. This coordinator is now fail-closed; restart and restore before dispatch.",
                exception);
        }
    }

    private void EnsureHealthy()
    {
        if (_persistenceFailure is not null)
            throw new InvalidOperationException(
                "Task dispatch is disabled because a prior journal write failed. Restart and restore from durable state before continuing.",
                _persistenceFailure);
    }
}
