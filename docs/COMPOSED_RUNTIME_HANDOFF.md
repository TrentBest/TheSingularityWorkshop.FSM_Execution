# Composed Runtime Handoff

## Purpose

This document defines the current contract boundary between MicroBundle composition and FSM_Execution. It prevents a plausible-looking adapter from claiming semantics that the upstream packages do not yet provide.

## Ownership

- **MicroBundleDomain** owns neutral bundle identity, dependencies, provider declarations, and any future typed work-unit/scheduling-intent contract.
- **FSM_COS** validates manifests, resolves dependency closure, loads bundles, runs bounded arbitration, and returns a `RuntimeAssembly`. It is the composition crane, not the live scheduler or executor.
- **FSM_Execution** owns execution lifecycle, scheduling decisions, provider dispatch, outcomes, cancellation, and cleanup once a real executable contract is supplied.
- **Execution providers** perform concrete work against capabilities/resources supported by the host.
- **Hosts** supply credentials, authenticated identity, concrete capabilities, and presentation. They do not recreate the scheduler.
- **StoryBuilder** owns the visitor narrative and continuity; it cannot turn a planned integration into a technical claim.

## What the inspected contracts actually provide

| Boundary | Implemented contract | Not established by that contract |
|---|---|---|
| MicroBundleDomain | `IMicroBundle` descriptor, dependencies, `Load`, bounded `Arbitrate`; additive portable identity/dependency declarations; versioned provider references; optional `IMicroBundlePreparable` and host-facing typed provider-resolution seam | Generic executable work unit, runtime provider dispatch/invocation protocol, cadence/priority/readiness semantics, same-frame producer/consumer contract |
| FSM_COS composition | Resolves dependencies, prepares opted-in bundles in deterministic bundle-ID order before `Load`, and can use an optional host-supplied typed provider resolver in source/opt-in builds | Runtime process scheduling, work-unit dispatch, automatic bootstrap/deferred promotion, effective ontology/provenance graph |
| FSM_COS `RuntimeAssembly` | Loaded bundle references, runtime identity, arbitration-round information, intent, and applicable resolved configuration | Generic `Execute`/`Tick`/start/pause/step/stop/dispose contract; host-neutral work-unit collection |
| FSM_Execution workflow runtime | Validated `WorkflowDefinition`, registered handlers, sequential `WorkflowRunner`, FSM_API-backed workflow-run lifecycle | Semantically equivalent execution of an assembled MicroBundle runtime |

**Provider contract refinement (development source, 2026-12-10):** MicroBundleDomain now has additive `IPortableMicroBundle` identity/dependency declarations, versioned `MicroBundleProviderReference` values, `IMicroBundlePreparable`, `IMicroBundlePreparationContext`, and `IMicroBundleProviderResolver`. FSM_COS implements the preparation context and can accept a host-supplied resolver; its tested preparation phase resolves exact declared provider handles in deterministic bundle-ID order before any bundle `Load` callback. Preparation failure is surfaced as a distinct composition phase. These are real composition-time capabilities, not merely provider-ID strings. They still do **not** define an executable work unit, a runtime provider-dispatch protocol, scheduling intent, or an execution/tick lifecycle. The typed handle is resolved for a bundle's preparation/composition use; it is not evidence that FSM_Execution can schedule or invoke arbitrary work through it.

A dependency/load edge is not a same-frame execution dependency, and a process group is not by itself a scheduling policy.

## Development-source refinement: typed composition preparation (2026-12-10)

The upstream development sources have advanced beyond the earlier provider-ID-only baseline. The current inspected checkpoints are:

- [MicroBundleDomain development at `af30f943bb227480e4b340647be99374c86237ed`](https://github.com/TrentBest/TheSingularityWorkshop.MicroBundleDomain/tree/af30f943bb227480e4b340647be99374c86237ed): `IPortableMicroBundle` adds portable ontology/version identity and portable dependency declarations without replacing numeric runtime IDs; `IMicroBundlePreparable` and `IMicroBundlePreparationContext` define an optional pre-load preparation seam; `MicroBundleProviderReference` pins bundle ID/version and provider ID/contract version; `IMicroBundleProviderResolver` is host-owned.
- [FSM_COS development at `4e6a3ef9aff439ada39ddc5943cef379d3bf5468`](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/tree/4e6a3ef9aff439ada39ddc5943cef379d3bf5468): `FsmCos.Execute` / `TryExecute` accept an optional resolver in repository-source or opt-in typed-preparation builds. The composition preparation phase builds a deterministic version-pinned provider snapshot, validates exact references against loaded bundle declarations, resolves typed handles through the host resolver, and completes before any `Load` callback. Tests cover ordering, exact version matching, resolver absence/mismatch, and failure before loading.
- The opt-in build symbols are `WORKSHOP_USE_REPOSITORY_SOURCES` and `WORKSHOP_ENABLE_TYPED_PROVIDER_PREPARATION`; the published package dependency baseline remains separate from these development-source capabilities.

This advances the **composition/provider-access** side of the architecture. It does not close MicroBundleDomain #19: there is still no domain-owned declaration of executable work units, scheduling priority/cadence/readiness, execution dependencies, overload semantics, or work outcomes. `RuntimeAssembly` remains a composition result containing loaded bundle references and composition metadata; it does not expose a generic work queue, executable work-unit collection, runtime provider-dispatch contract, or scheduler. FSM_Execution therefore still must not infer work from providers, bundle load order, or preparation callbacks.

## Current integration decision

There is no direct `RuntimeAssembly → WorkflowDefinition` conversion. There is no generic assembly executor in FSM_Execution today. Do not:

- flatten each bundle or provider into an arbitrary workflow step;
- add a made-up `Execute` or `Tick` method to `IMicroBundle`;
- infer provider invocation from string identifiers;
- reinterpret FSM_COS dependency/load order as runtime priority or cadence;
- tick or destroy a shared FSM_API processing group without explicit ownership of its handles;
- introduce a second runner or a host-specific scheduler into the domain/core layer.

This is an explicit integration gap, not a reason to weaken the ownership boundary. The existing workflow runner remains useful for registered sequential operations; it is not the execution adapter for RuntimeAssembly.

## Required upstream sequence

1. **MicroBundleDomain capability/effective-composition discovery (#20).** Define what contributions exist after layer composition and experience arbitration, including ownership, dependency/correctness constraints, and provenance. Keep ontology, provider capability, representation, and scheduling separate.
2. **MicroBundleDomain work-unit and scheduling-intent contract (#19).** Only after #20 informs the meaning of executable work, define the smallest versioned, serializable declaration that distinguishes work identity, required versus optional capabilities, dependencies, eligibility/cadence where supportable, and deterministic defaults/validation.
3. **FSM_COS preservation (#48).** Preserve the domain-owned declarations through manifest resolution and RuntimeAssembly without taking ownership of runtime scheduling. Test exact metadata survival and deterministic rejection of missing/contradictory declarations.
4. **FSM_Execution adapter (#2).** Accept the typed assembly/declaration handoff, interpret supported intent, select registered providers, enforce dependency correctness, report decisions/outcomes, and own cancellation/quiescence/cleanup.
5. **Host vertical proof.** Prove the actual manifest → FSM_COS → RuntimeAssembly → FSM_Execution → host-provider path with real development-source packages and deterministic tests. Do not label an in-memory fixture or synthetic projection as live host integration.

## Execution safety and lifecycle acceptance gates

Before an assembly adapter is review-ready, tests must demonstrate:

- a typed input contract that does not serialize live bundle instances or silently erase their identity/provenance;
- deterministic work identity and provider resolution, with required/optional capability semantics;
- dependency ordering that priority cannot override, including producer-before-consumer behavior for same-frame data;
- parallel eligibility only for independent work or a tested synchronization boundary;
- explicit ownership of every FSM_API handle/group the runtime creates, with no shared-group destruction;
- cancellation that stops new dispatch, quiesces in-flight work according to provider guarantees, and disposes only runtime-owned resources;
- isolation between two simultaneous runtimes during tick, cancellation, failure, and disposal;
- deterministic outcomes and diagnostics for unsupported capabilities, provider failure, malformed declarations, overload, and cancellation;
- serialization/versioning and compatibility tests for any domain-owned declarations carried through composition.

If an upstream contract is not ready, the correct behavior is to keep the boundary explicit and report the blocker—not invent a local substitute.

## Current source and coordination references

- [MicroBundleDomain #20 — effective capabilities and arbitration discovery](https://github.com/TrentBest/TheSingularityWorkshop.MicroBundleDomain/issues/20)
- [MicroBundleDomain #19 — domain-owned scheduling intent](https://github.com/TrentBest/TheSingularityWorkshop.MicroBundleDomain/issues/19)
- [FSM_COS #48 — preserve declarations through RuntimeAssembly](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/issues/48)
- [FSM_COS #57 — integrate FSM_Execution as execution boundary](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/issues/57)
- [FSM_Execution #2 — schedule composed MicroBundle work](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/2)
- [FSM_Execution architecture](ARCHITECTURE.md)

The source facts above are the inspected development contracts recorded in the linked upstream coordination issues. Reinspect exact development revisions before implementing or freezing a public adapter. No NuGet publication, merge, deployment, release, or canonical-branch mutation is implied by this document.
