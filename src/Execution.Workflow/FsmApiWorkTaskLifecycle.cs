using System.Collections.Concurrent;
using TheSingularityWorkshop.FSM_API;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Owns FSM_API handles for governed repository-task lifecycle. Execution retains task
/// provenance, leases, evidence, attempts, and authorization; FSM_API is authoritative
/// for operational state and transition legality.
/// </summary>
internal static class ExecutionFsmApiRegistryGate
{
    internal static readonly object Sync = new();
}

internal sealed class FsmApiWorkTaskLifecycle : IDisposable
{
    private static readonly ConcurrentDictionary<(WorkTaskStatus Previous, WorkTaskStatus Next), Lazy<bool>>
        TransitionCache = new();

    private static readonly (WorkTaskStatus Previous, WorkTaskStatus Next, bool RequiresApprovedRecovery)[] Edges =
    [
        (WorkTaskStatus.Queued, WorkTaskStatus.Claimed, false),
        (WorkTaskStatus.Claimed, WorkTaskStatus.Investigating, false),
        (WorkTaskStatus.Claimed, WorkTaskStatus.Blocked, false),
        (WorkTaskStatus.Claimed, WorkTaskStatus.CodeRed, false),
        (WorkTaskStatus.Claimed, WorkTaskStatus.HandedOff, false),
        (WorkTaskStatus.Claimed, WorkTaskStatus.Stopped, false),
        (WorkTaskStatus.Claimed, WorkTaskStatus.Failed, false),
        (WorkTaskStatus.Investigating, WorkTaskStatus.Implementing, false),
        (WorkTaskStatus.Investigating, WorkTaskStatus.Blocked, false),
        (WorkTaskStatus.Investigating, WorkTaskStatus.CodeRed, false),
        (WorkTaskStatus.Investigating, WorkTaskStatus.Stopped, false),
        (WorkTaskStatus.Investigating, WorkTaskStatus.Failed, false),
        (WorkTaskStatus.Investigating, WorkTaskStatus.Claimed, false),
        (WorkTaskStatus.Implementing, WorkTaskStatus.Validating, false),
        (WorkTaskStatus.Implementing, WorkTaskStatus.Blocked, false),
        (WorkTaskStatus.Implementing, WorkTaskStatus.CodeRed, false),
        (WorkTaskStatus.Implementing, WorkTaskStatus.Stopped, false),
        (WorkTaskStatus.Implementing, WorkTaskStatus.Failed, false),
        (WorkTaskStatus.Implementing, WorkTaskStatus.Claimed, false),
        (WorkTaskStatus.Validating, WorkTaskStatus.RepairRequired, false),
        (WorkTaskStatus.Validating, WorkTaskStatus.ReviewReady, false),
        (WorkTaskStatus.Validating, WorkTaskStatus.Blocked, false),
        (WorkTaskStatus.Validating, WorkTaskStatus.CodeRed, false),
        (WorkTaskStatus.Validating, WorkTaskStatus.Stopped, false),
        (WorkTaskStatus.Validating, WorkTaskStatus.Failed, false),
        (WorkTaskStatus.Validating, WorkTaskStatus.Claimed, false),
        (WorkTaskStatus.RepairRequired, WorkTaskStatus.Implementing, false),
        (WorkTaskStatus.RepairRequired, WorkTaskStatus.Blocked, false),
        (WorkTaskStatus.RepairRequired, WorkTaskStatus.CodeRed, false),
        (WorkTaskStatus.RepairRequired, WorkTaskStatus.Stopped, false),
        (WorkTaskStatus.RepairRequired, WorkTaskStatus.Failed, false),
        (WorkTaskStatus.RepairRequired, WorkTaskStatus.Claimed, false),
        (WorkTaskStatus.Blocked, WorkTaskStatus.Claimed, false),
        (WorkTaskStatus.Blocked, WorkTaskStatus.Stopped, false),
        (WorkTaskStatus.Blocked, WorkTaskStatus.Failed, false),
        (WorkTaskStatus.CodeRed, WorkTaskStatus.Investigating, true),
        (WorkTaskStatus.CodeRed, WorkTaskStatus.Blocked, false),
        (WorkTaskStatus.CodeRed, WorkTaskStatus.Stopped, false),
        (WorkTaskStatus.CodeRed, WorkTaskStatus.Failed, false),
        (WorkTaskStatus.ReviewReady, WorkTaskStatus.HandedOff, false),
        (WorkTaskStatus.ReviewReady, WorkTaskStatus.Stopped, false)
    ];

    private readonly string _processingGroup = $"Execution.WorkTask.{Guid.NewGuid():N}";
    private readonly string _definitionName = $"Execution.WorkTask.Lifecycle.{Guid.NewGuid():N}";
    private readonly Dictionary<string, (FSMHandle Handle, WorkTaskLifecycleContext Context)> _tasks =
        new(StringComparer.Ordinal);
    private bool _disposed;

    public FsmApiWorkTaskLifecycle()
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            var builder = FsmApi.Create.CreateFiniteStateMachine(_definitionName,
                processRate: -1, processingGroup: _processingGroup);

            // FSM_API initializes from the first registered state; make Queued explicit.
            builder.State(nameof(WorkTaskStatus.Queued), null, null, null);
            foreach (var status in Enum.GetValues<WorkTaskStatus>())
            {
                if (status != WorkTaskStatus.Queued)
                    builder.State(status.ToString(), null, null, null);
            }

            builder.WithInitialState(nameof(WorkTaskStatus.Queued));
            foreach (var edge in Edges)
            {
                builder.Transition(edge.Previous.ToString(), edge.Next.ToString(),
                    context => IsRequested(context, edge.Next) &&
                        (!edge.RequiresApprovedRecovery ||
                         context is WorkTaskLifecycleContext lifecycle && lifecycle.AllowApprovedRecovery));
            }

            builder.BuildDefinition();
        }
    }

    public void CreateTask(string taskId)
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(taskId) || _tasks.ContainsKey(taskId))
            throw new InvalidOperationException("A unique task identity is required for an FSM_API lifecycle handle.");

        var context = new WorkTaskLifecycleContext(taskId);
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            var handle = FsmApi.Create.CreateInstance(_definitionName, context, _processingGroup);
            if (!StringComparer.Ordinal.Equals(handle.CurrentState, nameof(WorkTaskStatus.Queued)))
            {
                context.IsValid = false;
                FsmApi.Interaction.DestroyInstance(handle);
                throw new InvalidOperationException("FSM_API did not initialize the task in Queued.");
            }

            _tasks.Add(taskId, (handle, context));
        }
    }

    public WorkTaskStatus GetStatus(string taskId)
    {
        ThrowIfDisposed();
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            var handle = GetTask(taskId).Handle;
            return ReadStatus(handle);
        }
    }

    public void Transition(string taskId, WorkTaskStatus target, bool allowApprovedRecovery = false)
    {
        ThrowIfDisposed();
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            var (handle, context) = GetTask(taskId);
            var current = ReadStatus(handle);
            if (current == target)
                throw new InvalidOperationException(
                    $"A same-state work-task transition '{current}' -> '{target}' is not an accepted lifecycle event.");

            context.RequestedState = target.ToString();
            context.AllowApprovedRecovery = allowApprovedRecovery;
            try
            {
                FsmApi.Interaction.Update(_processingGroup);
            }
            finally
            {
                context.RequestedState = null;
                context.AllowApprovedRecovery = false;
            }

            if (!StringComparer.Ordinal.Equals(handle.CurrentState, target.ToString()))
                throw new InvalidOperationException(
                    $"FSM_API rejected work-task transition '{current}' -> '{target}'.");
        }
    }

    public void DestroyTask(string taskId)
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            if (!_tasks.Remove(taskId, out var task))
                return;
            task.Context.IsValid = false;
            FsmApi.Interaction.DestroyInstance(task.Handle);
        }
    }

    public void Dispose()
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            if (_disposed)
                return;

            foreach (var (handle, context) in _tasks.Values)
            {
                context.IsValid = false;
                FsmApi.Interaction.DestroyInstance(handle);
            }

            _tasks.Clear();
            if (FsmApi.Interaction.Exists(_definitionName, _processingGroup))
                FsmApi.Interaction.DestroyFiniteStateMachine(_definitionName, _processingGroup);
            _disposed = true;
        }
    }

    /// <summary>
    /// Validates an edge using the same FSM_API definition used by live tasks. Durable
    /// replay therefore cannot drift onto a separately maintained transition table.
    /// </summary>
    public static bool IsTransitionAllowed(WorkTaskStatus previous, WorkTaskStatus next)
    {
        if (!Enum.IsDefined(previous) || !Enum.IsDefined(next) || previous == next)
            return false;

        return TransitionCache.GetOrAdd((previous, next), edge =>
            new Lazy<bool>(() => ProbeTransition(edge.Previous, edge.Next),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    private static bool ProbeTransition(WorkTaskStatus previous, WorkTaskStatus next)
    {
        using var lifecycle = new FsmApiWorkTaskLifecycle();
        var taskId = $"transition-probe-{Guid.NewGuid():N}";
        lifecycle.CreateTask(taskId);
        try
        {
            // Move a fresh handle to the edge's source using the same FSM_API graph.
            if (previous != WorkTaskStatus.Queued)
            {
                var path = FindPath(WorkTaskStatus.Queued, previous);
                if (path is null)
                    return false;
                foreach (var state in path)
                    lifecycle.Transition(taskId, state,
                        allowApprovedRecovery: state == WorkTaskStatus.Investigating &&
                            previous == WorkTaskStatus.Investigating &&
                            path.Contains(WorkTaskStatus.CodeRed));
            }

            lifecycle.Transition(taskId, next);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static IReadOnlyList<WorkTaskStatus>? FindPath(WorkTaskStatus start, WorkTaskStatus target)
    {
        var queue = new Queue<(WorkTaskStatus State, List<WorkTaskStatus> Path)>();
        var visited = new HashSet<WorkTaskStatus> { start };
        queue.Enqueue((start, new List<WorkTaskStatus>()));
        while (queue.Count > 0)
        {
            var (state, path) = queue.Dequeue();
            foreach (var edge in Edges.Where(edge => edge.Previous == state))
            {
                if (edge.RequiresApprovedRecovery)
                    continue;
                var nextPath = new List<WorkTaskStatus>(path) { edge.Next };
                if (edge.Next == target)
                    return nextPath;
                if (visited.Add(edge.Next))
                    queue.Enqueue((edge.Next, nextPath));
            }
        }
        return null;
    }

    private (FSMHandle Handle, WorkTaskLifecycleContext Context) GetTask(string taskId) =>
        _tasks.TryGetValue(taskId, out var task)
            ? task
            : throw new KeyNotFoundException($"No FSM_API lifecycle handle exists for task '{taskId}'.");

    private static WorkTaskStatus ReadStatus(FSMHandle handle) =>
        Enum.TryParse<WorkTaskStatus>(handle.CurrentState, ignoreCase: false, out var status) &&
        Enum.IsDefined(status)
            ? status
            : throw new InvalidOperationException($"FSM_API returned unknown work-task state '{handle.CurrentState}'.");

    private static bool IsRequested(IStateContext context, WorkTaskStatus target) =>
        context is WorkTaskLifecycleContext lifecycle &&
        StringComparer.Ordinal.Equals(lifecycle.RequestedState, target.ToString());

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}

internal sealed class WorkTaskLifecycleContext(string taskId) : IStateContext
{
    public string Name { get; set; } = $"Execution work task {taskId}";
    public bool IsValid { get; set; } = true;
    public string? RequestedState { get; set; }
    public bool AllowApprovedRecovery { get; set; }
}
