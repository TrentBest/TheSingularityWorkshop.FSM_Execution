namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Couples coordinator mutations to the local journal. If a journal write fails after
/// an in-memory mutation, this adapter permanently fails closed for the process; callers
/// must restart and restore from the journal before accepting more work.
/// </summary>
public sealed class PersistentWorkTaskCoordinator : IDisposable
{
    private readonly object _gate = new();
    private readonly WorkTaskCoordinator _coordinator;
    private readonly JsonlWorkTaskStore _store;
    private readonly JsonlWorkTaskRepairAttemptJournal? _repairAttemptJournal;
    private Exception? _persistenceFailure;
    private bool _disposed;

    public PersistentWorkTaskCoordinator(JsonlWorkTaskStore store,
        JsonlWorkTaskRepairAttemptJournal? repairAttemptJournal = null,
        ICodeRedRecoveryReceiptVerifier? recoveryReceiptVerifier = null,
        IHostTaskActionReceiptVerifier? hostTaskActionReceiptVerifier = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _repairAttemptJournal = repairAttemptJournal;
        _coordinator = new WorkTaskCoordinator(recoveryReceiptVerifier, hostTaskActionReceiptVerifier);
        try
        {
            var snapshots = _store.GetAll();
            if (_repairAttemptJournal is not null)
                ReconcileRepairAttemptHistory(snapshots, _repairAttemptJournal.GetAll());
            else if (snapshots.Any(snapshot => snapshot.Events.Any(item =>
                item.CiRunId.HasValue || item.CiRunAttempt.HasValue || item.EvidencePayloadSha256 is not null)))
                throw new InvalidDataException(
                    "Persisted CI repair decisions require their durable repair-attempt journal during restore.");
            foreach (var snapshot in snapshots)
                _coordinator.Restore(snapshot);
        }
        catch
        {
            // Do not leak FSM_API handles if a later durable snapshot fails replay.
            _coordinator.Dispose();
            throw;
        }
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


    /// <summary>Consumes a signed host decision and persists its explicit Host audit event.</summary>
    public WorkTaskSnapshot ResolveBlockedTask(string taskId, HostTaskActionReceipt receipt,
        DateTimeOffset now, string reason)
    {
        lock (_gate)
        {
            EnsureHealthy();
            var snapshot = _coordinator.ResolveBlockedTask(taskId, receipt, now, reason);
            return Persist(snapshot);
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

    /// <summary>
    /// Cross-checks the two independently durable journals before dispatch resumes.
    /// A single newest attempt without a task decision is a recoverable append-before-decision
    /// crash window; every other mismatch is ambiguous evidence and fails closed.
    /// </summary>
    private static void ReconcileRepairAttemptHistory(
        IReadOnlyList<WorkTaskSnapshot> snapshots,
        IReadOnlyList<WorkTaskRepairAttempt> attempts)
    {
        var tasks = snapshots.ToDictionary(item => item.Request.TaskId, StringComparer.Ordinal);
        foreach (var attempt in attempts)
        {
            if (!tasks.TryGetValue(attempt.TaskId, out var snapshot) ||
                attempt.CorrelationId != snapshot.Request.CorrelationId ||
                !string.Equals(attempt.Repository, snapshot.Request.Repository, StringComparison.OrdinalIgnoreCase) ||
                attempt.AttemptNumber > snapshot.Attempt)
                throw new InvalidDataException(
                    $"Repair-attempt history for '{attempt.TaskId}' does not belong to a restored task and validation attempt.");
        }

        foreach (var snapshot in snapshots)
        {
            var taskAttempts = attempts.Where(item => item.TaskId == snapshot.Request.TaskId)
                .OrderBy(item => item.AttemptNumber).ToArray();
            var decisionEvents = snapshot.Events.Where(item =>
                item.CiRunId.HasValue || item.CiRunAttempt.HasValue || item.EvidencePayloadSha256 is not null).ToArray();

            var reconciledAttemptNumbers = new HashSet<int>();
            var previousDecisionAttemptNumber = 0;
            foreach (var decisionEvent in decisionEvents)
            {
                var matchingAttempts = taskAttempts.Where(attempt =>
                    attempt.CiRunId == decisionEvent.CiRunId &&
                    attempt.CiRunAttempt == decisionEvent.CiRunAttempt &&
                    string.Equals(attempt.EvidencePayloadSha256, decisionEvent.EvidencePayloadSha256,
                        StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matchingAttempts.Length != 1 ||
                    !reconciledAttemptNumbers.Add(matchingAttempts[0].AttemptNumber) ||
                    matchingAttempts[0].AttemptNumber <= previousDecisionAttemptNumber)
                    throw new InvalidDataException(
                        $"Task '{snapshot.Request.TaskId}' contains a duplicated, missing, or out-of-order CI decision record.");
                previousDecisionAttemptNumber = matchingAttempts[0].AttemptNumber;
            }

            var unmatched = taskAttempts.Where(attempt =>
                !reconciledAttemptNumbers.Contains(attempt.AttemptNumber)).ToArray();
            var recoverableOrphan = unmatched.Length == 1 &&
                ReferenceEquals(unmatched[0], taskAttempts.LastOrDefault()) &&
                unmatched[0].AttemptNumber == snapshot.Attempt &&
                snapshot.Status is WorkTaskStatus.Validating or WorkTaskStatus.CodeRed;
            if (unmatched.Length != 0 && !recoverableOrphan)
                throw new InvalidDataException(
                    $"Repair-attempt history for '{snapshot.Request.TaskId}' contains an orphan or out-of-order attempt that cannot be safely replayed.");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _coordinator.Dispose();
        }
    }

    private void EnsureHealthy()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(PersistentWorkTaskCoordinator));
        if (_persistenceFailure is not null)
            throw new InvalidOperationException(
                "Task dispatch is disabled because a prior journal write failed. Restart and restore from durable state before continuing.",
                _persistenceFailure);
    }
}
