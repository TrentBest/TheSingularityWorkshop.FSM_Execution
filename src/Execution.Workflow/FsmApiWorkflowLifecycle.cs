using TheSingularityWorkshop.FSM_API;

namespace TheSingularityWorkshop.Execution;

/// <summary>
/// Uses FSM_API as the authoritative transition engine for retained workflow-run lifecycle.
/// Execution retains workflow meaning and asynchronous orchestration; FSM_API owns state mechanics.
/// </summary>
internal sealed class FsmApiWorkflowLifecycle : IDisposable
{
    private readonly string _processingGroup = $"Execution.Workflow.{Guid.NewGuid():N}";
    private readonly string _definitionName = $"Execution.Workflow.Lifecycle.{Guid.NewGuid():N}";
    private readonly Dictionary<Guid, (FSMHandle Handle, WorkflowRunLifecycleContext Context)> _runs = new();
    private bool _disposed;

    public FsmApiWorkflowLifecycle()
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            FsmApi.Create.CreateFiniteStateMachine(_definitionName, processRate: -1,
                    processingGroup: _processingGroup)
                .State(nameof(WorkflowRunStatus.Accepted), null, null, null)
                .State(nameof(WorkflowRunStatus.Running), null, null, null)
                .State(nameof(WorkflowRunStatus.Succeeded), null, null, null)
                .State(nameof(WorkflowRunStatus.Failed), null, null, null)
                .State(nameof(WorkflowRunStatus.Cancelled), null, null, null)
                .State(nameof(WorkflowRunStatus.TimedOut), null, null, null)
                .State(nameof(WorkflowRunStatus.Invalid), null, null, null)
                .WithInitialState(nameof(WorkflowRunStatus.Accepted))
                .Transition(nameof(WorkflowRunStatus.Accepted), nameof(WorkflowRunStatus.Running),
                    context => IsRequested(context, WorkflowRunStatus.Running))
                .Transition(nameof(WorkflowRunStatus.Accepted), nameof(WorkflowRunStatus.Cancelled),
                    context => IsRequested(context, WorkflowRunStatus.Cancelled))
                .Transition(nameof(WorkflowRunStatus.Running), nameof(WorkflowRunStatus.Succeeded),
                    context => IsRequested(context, WorkflowRunStatus.Succeeded))
                .Transition(nameof(WorkflowRunStatus.Running), nameof(WorkflowRunStatus.Failed),
                    context => IsRequested(context, WorkflowRunStatus.Failed))
                .Transition(nameof(WorkflowRunStatus.Running), nameof(WorkflowRunStatus.Cancelled),
                    context => IsRequested(context, WorkflowRunStatus.Cancelled))
                .Transition(nameof(WorkflowRunStatus.Running), nameof(WorkflowRunStatus.TimedOut),
                    context => IsRequested(context, WorkflowRunStatus.TimedOut))
                .Transition(nameof(WorkflowRunStatus.Running), nameof(WorkflowRunStatus.Invalid),
                    context => IsRequested(context, WorkflowRunStatus.Invalid))
                .BuildDefinition();
        }
    }

    public void CreateRun(Guid runId)
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            ThrowIfDisposed();
            if (_runs.ContainsKey(runId))
                throw new InvalidOperationException($"Workflow run '{runId}' already has an FSM_API lifecycle handle.");

            var context = new WorkflowRunLifecycleContext(runId);
            var handle = FsmApi.Create.CreateInstance(_definitionName, context, _processingGroup);
            if (!StringComparer.Ordinal.Equals(handle.CurrentState, nameof(WorkflowRunStatus.Accepted)))
            {
                context.IsValid = false;
                FsmApi.Interaction.DestroyInstance(handle);
                throw new InvalidOperationException("FSM_API did not initialize the workflow run in Accepted.");
            }

            _runs.Add(runId, (handle, context));
        }
    }

    public WorkflowRunStatus GetStatus(Guid runId)
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            ThrowIfDisposed();
            var handle = GetRun(runId).Handle;
            return Enum.TryParse<WorkflowRunStatus>(handle.CurrentState, ignoreCase: false, out var status) &&
                Enum.IsDefined(status)
                ? status
                : throw new InvalidOperationException($"FSM_API returned unknown workflow lifecycle state '{handle.CurrentState}'.");
        }
    }

    public void Transition(Guid runId, WorkflowRunStatus target)
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            ThrowIfDisposed();
            var (handle, context) = GetRun(runId);
            var current = ReadStatus(handle);
            if (current == target)
                return;

            context.RequestedState = target.ToString();
            try
            {
                FsmApi.Interaction.Update(_processingGroup);
            }
            finally
            {
                context.RequestedState = null;
            }

            if (!StringComparer.Ordinal.Equals(handle.CurrentState, target.ToString()))
                throw new InvalidOperationException(
                    $"FSM_API rejected workflow lifecycle transition '{current}' -> '{target}'.");
        }
    }

    public void Dispose()
    {
        lock (ExecutionFsmApiRegistryGate.Sync)
        {
            if (_disposed)
                return;

            foreach (var (handle, context) in _runs.Values)
            {
                context.IsValid = false;
                FsmApi.Interaction.DestroyInstance(handle);
            }

            _runs.Clear();
            if (FsmApi.Interaction.Exists(_definitionName, _processingGroup))
                FsmApi.Interaction.DestroyFiniteStateMachine(_definitionName, _processingGroup);
            _disposed = true;
        }
    }

    private (FSMHandle Handle, WorkflowRunLifecycleContext Context) GetRun(Guid runId) =>
        _runs.TryGetValue(runId, out var run)
            ? run
            : throw new KeyNotFoundException($"No FSM_API lifecycle handle exists for workflow run '{runId}'.");

    private static WorkflowRunStatus ReadStatus(FSMHandle handle) =>
        Enum.TryParse<WorkflowRunStatus>(handle.CurrentState, ignoreCase: false, out var status) &&
        Enum.IsDefined(status)
            ? status
            : throw new InvalidOperationException($"FSM_API returned unknown workflow lifecycle state '{handle.CurrentState}'.");

    private static bool IsRequested(IStateContext context, WorkflowRunStatus target) =>
        context is WorkflowRunLifecycleContext lifecycle &&
        StringComparer.Ordinal.Equals(lifecycle.RequestedState, target.ToString());

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);
}

internal sealed class WorkflowRunLifecycleContext(Guid runId) : IStateContext
{
    public string Name { get; set; } = $"Execution workflow run {runId:D}";
    public bool IsValid { get; set; } = true;
    public string? RequestedState { get; set; }
}
