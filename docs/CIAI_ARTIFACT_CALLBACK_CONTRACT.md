# CiAi artifact callback and evidence boundary

This contract describes the Execution-side receipt and consumption boundary. It deliberately separates authoritative workflow evidence from diagnostic test-result reports.

## Two distinct evidence contracts

### Authoritative target: ciai.workflow-evidence

CiAi's current alpha producer contract is `ciai.workflow-evidence`. Alpha contract evolution stays within this single unnumbered contract; there is no parallel evidence schema or compatibility fallback.

**Execution integration status: consumer and lifecycle composition implemented; live delivery remains unproven.** This branch contains the canonical CiAi packet adapter, persisted-dispatch and exact-run identity checks, independent provider-observation comparison, current protected-workflow trust re-evaluation, host-registered required-check validation, and durable packet staging/replay through `JsonlCiAiWorkflowEvidencePacketStore`. `ExecutionCiAiWorkflowEvidenceAcceptanceService` composes observer-driven and authenticated-notice acceptance paths and exposes `AcceptAndApply`. `PersistentWorkTaskCoordinator.ApplyAcceptedWorkflowEvidence` rebinds accepted evidence to the persisted request mapping, exact run, staged packet bytes/digest, candidate/workflow/event identities, and durable repair-attempt journal before applying lifecycle policy. The GitHub App RS256 credential provider, repository-scoped host adapters, and independent protected-ref/candidate/source-run observer are now integrated on this branch. These components are contract-tested, but no live authenticated notice → artifact retrieval → provider observation → trust re-evaluation → durable staging → lifecycle transition has yet been demonstrated.

Only an independently validated unnumbered packet, rebound to the persisted dispatch intent and exact provider run/attempt under current host policy, may drive task lifecycle decisions or repair policy.

The authoritative consumer must bind the packet to the persisted dispatch intent and exact provider run/attempt, including:

- repository and task/correlation identity;
- trusted workflow path, workflow ref, and workflow-definition SHA;
- workflow event and event SHA;
- candidate branch/ref and exact candidate commit SHA;
- exact run ID and run attempt;
- complete required-check discovery and each required check's terminal status/conclusion;
- packet digest and observation time.

The lifecycle journal and decision policy identify the unnumbered contract, but that identifier alone is not proof that a packet was accepted. The parser, host trust re-evaluation, durable staging/recovery, exact packet digest binding, independent observations, and authenticated delivery/receipt path must work together before an attempt can be treated as authoritative.

### Diagnostic only: ciai.test-results

The test-results report may contain bounded TRX summaries, failed test identities, reason codes, and source-artifact lineage. It is not the workflow gate and cannot:

- move a task into RepairRequired or ReviewReady;
- establish that required checks passed or failed;
- satisfy a required check;
- grant a repository capability;
- authorize a write, merge, package publication, or deployment.

Execution may consume this report only after the task is already RepairRequired from a matching independently validated unnumbered packet event and durable authoritative attempt. The consumer remains diagnostic-only and cannot create that precondition itself; the full authenticated packet-delivery and lifecycle path remains unproven end to end. The report must match the same repository, candidate SHA, run ID, and attempt. Its provider-observed job status/conclusion and nested source-artifact identity are independently checked. The consumer returns a diagnostic-only context for HeadlessAi; it does not create a WorkTaskRepairAttempt or mutate task state.

## Artifact-ready notice

The host-neutral ingress accepts the exact request body bytes and validates the notice against the persisted dispatch mapping and exact run binding. The HTTP adapter exposes:

- POST /api/v1/integrations/ciai/artifact-ready

The route enforces a 64 KiB body limit. The host-supplied ICiAiArtifactNoticeAuthenticator must authenticate the sender before the notice is accepted. A successful response means only that a valid notice identity was durably receipted; it does not mean the artifact bytes have been downloaded or verified.

Duplicate notice identities are idempotent. A repeated identity with different payload content is a conflict and fails closed.

## Retrieval and nested source-artifact binding

The report artifact retrieval coordinator:

- accepts only configured HTTPS origins;
- rejects redirects;
- enforces response-size limits;
- verifies the exact notice-bound digest and media type.

The nested source-artifact archive verifier accepts exactly the configured TRX and provenance entries, rejects unsafe/duplicate paths, and bounds archive size, extracted size, and compression ratio.

CiAiSourceArtifactBindingFactory creates the nested source binding only from both:
1. independently observed provider run/job/artifact metadata; and
2. the exact downloaded archive bytes whose provider digest and size are verified.

The factory does not fetch or authenticate provider metadata. The host must obtain it from authenticated provider API responses, not from fields inside the report JSON.

## HeadlessAi and human approval

The diagnostic context is passed to HeadlessAi only when the task is already RepairRequired and the exact prior completed turn/candidate are supplied. The accepted report remains opaque and digest-bound; it is context, not authorization.

HeadlessAi may propose bounded operations. Execution rechecks policy, task lease, capability scope, expiry, and path/action limits. Operations requiring human approval are persisted in the approval queue. A durable Executing fence is written before external side effects; an interrupted operation is indeterminate and is never automatically replayed.

## Production-host work still required

- Register a production request-scoped OIDC/JWT authenticator for `ICiAiArtifactNoticeAuthenticator` (signature, issuer, audience, subject, scope, expiry, and sender-repository authorization).
- Register the integrated GitHub App credential provider and provider-observation adapters in the production host with a pinned HTTPS client, automatic redirects/proxies disabled, least-privilege installation permissions, and host-managed secrets. The provider contract tests use generated RSA keys; no live App token exchange has been performed. The production archive-download adapter and its redirect boundary still require host wiring and live validation.
- Wire the ingress, evidence acceptance, lifecycle application, and approval endpoints into the authoritative host with explicit DI registrations and authorization policy.
- Complete a live end-to-end run using a real candidate commit and real GitHub Actions artifacts, including restart/fault-injection coverage across receipt, retrieval, staging, and lifecycle application.

The deterministic tests exercise these boundaries with fakes; they do not prove the live provider adapters are deployed or configured.
