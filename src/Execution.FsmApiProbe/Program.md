<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Program.cs — FSM_API CI probe

**Author moniker:** Trent Best

## Purpose

A deliberately small executable integration probe for FSM_Execution's first CI experiment. It consumes the published `TheSingularityWorkshop.FSM_API` 1.0.13 package, creates a named two-state definition, verifies the initial state, steps the FSM through the public update API, and asserts the terminal state.

The `finally` block destroys only the probe-owned definition. It intentionally avoids `ResetAPI`, because the soft-reset behavior is known to remove definitions and is not a safe cleanup boundary for this experiment.

## UML class card

```text
Program
--------------------------------
+ Main() : int
- FsmName : string
- ProcessingGroup : string
--------------------------------
Creates definition and instance
Checks Ready -> Complete
Cleans up its own definition
```

See [ExecutionFsmApiProbeUML.md](../../docs/UML/ExecutionFsmApiProbeUML.md) for the manually maintained neighborhood view.

## Verification

- [CI workflow](../../.github/workflows/execution-fsm-api-probe.yml)
- [Successful run](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/40021885286)

This is an API probe, not a manifest-driven workflow engine. It does not prove failure/recovery semantics, manifest validation, or cross-repository orchestration.

---

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
