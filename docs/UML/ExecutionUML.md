<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Execution Architecture UML

 > **Diagram status: CONCEPTUAL OVERVIEW.** The workflow-run and governed-task FSM_API adapters are implemented and source-documented separately; this high-level target drawing is not a class diagram or complete deployment view. No source types are inferred from this drawing.

## Target component flow

```mermaid
flowchart TD
    Author[Workflow author] --> Definition[Versioned workflow definition]
    Definition --> Validate[Execution validation boundary]
    Validate -->|valid| Execute[Workflow execution coordinator]
    Validate -->|invalid| Reject[Validation result / non-zero CI outcome]
    Execute --> Adapter[Capability adapter]
    Adapter -. only where supported by actual contracts .-> FSM[FSM_API]
    Adapter -. composition where verified .-> COS[FSM_COS]
    Execute --> Result[Step results and final outcome]
    Result --> CI[GitHub Actions job result and artifacts]
    Host[AnyApp / WebApp host] -. future hosting option .-> Execute
```

Solid arrows show the intended control flow. Dashed links are integration options that must be confirmed against the real APIs before implementation. This drawing does not claim those adapters or the execution coordinator exist.

## Use cases

```mermaid
flowchart LR
    Author[Workflow author] --> UC1((Define a workflow))
    CI[GitHub Actions] --> UC2((Run a workflow))
    CI --> UC3((Collect result and artifacts))
    Maintainer[Maintainer] --> UC4((Inspect a failed step))
    Maintainer --> UC5((Verify repeatability))
    Security[Repository security boundary] --> UC6((Reject unsafe or invalid input))
```

These are intended goals for the first experiment. Validate and refine them as runnable behavior and tests are added.

## Questions to settle from source evidence

- Which additional lifecycle mechanics, if any, should be shared between the workflow-run and governed-task adapters without merging their domain semantics?
- What work-unit and scheduling-intent contract must FSM_COS preserve before RuntimeAssembly can be handed to Execution?
- Which host-owned adapters are required for distributed lease arbitration, authenticated repository operations, and live evidence delivery?
- How should cross-process persistence and recovery preserve task-event provenance without duplicating FSM_API state?
- Which pieces belong in a host, a reusable package, and the CI workflow?

Source-backed lifecycle neighborhoods now exist for [workflow runs](FsmApiWorkflowLifecycleUML.md) and [governed tasks](FsmApiWorkTaskLifecycleUML.md). Keep this overview conceptual; add class diagrams only when actual declarations and source spans support them. Each significant adapter should have a separate neighborhood and companion documentation according to the Workshop standard.

---

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>
