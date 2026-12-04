# ADP implementation status

This page separates implemented contracts from the remaining production-host work. The test suite currently exercises the provider boundaries with deterministic fakes; that is not a claim that a live GitHub-to-HeadlessAi repair cycle has been completed.

## Implemented in the current integration branch

- **Artifact-ready ingress contract:** exact UTF-8 request bytes are authenticated by a host-supplied ICiAiArtifactNoticeAuthenticator, validated against the persisted dispatch mapping, and durably receipted before acknowledgement.
- **HTTP ingress adapter:** POST /api/v1/integrations/ciai/artifact-ready enforces a 64 KiB request-body limit and maps accepted, duplicate, conflict, unauthorized, and invalid-notice outcomes.
- **Report retrieval and verification:** the artifact retrieval coordinator consumes only explicitly registered HTTPS origins, rejects redirects, enforces bounded content, and verifies the notice-bound digest.
- **Nested source-artifact verification:** the archive verifier accepts exactly the configured TRX and provenance entries, checks the provider-observed archive digest and size, and bounds extraction and compression ratio. CiAiSourceArtifactBindingFactory binds the extracted payload to provider-observed run/job/artifact metadata.
- **Diagnostic report consumption:** CiAiTestResultReportConsumer validates ciai.test-results.v1, the immutable dispatch/run binding, candidate SHA, provider-observed job status/conclusion, report digest, and nested source-artifact identity. It returns an internally constructed diagnostic context only; it cannot mutate task state or create a repair attempt.
- **Authoritative V1 evidence acceptance — implemented:** `CiAiWorkflowEvidencePacketConsumer` parses CiAi's canonical `ciai.workflow-evidence.v1` bytes, checks the persisted dispatch/run/candidate identities and packet digest, compares provider run/job and provenance facts against independent host observations, re-evaluates protected workflow trust from independently retrieved workflow bytes, validates host-registered required checks, and durably stages the exact packet bytes in `JsonlCiAiWorkflowEvidencePacketStore`. `ExecutionCiAiWorkflowEvidenceAcceptanceService` composes both a host-driven `ObserveAndAccept` path and an authenticated-notice/retrieval `Accept` path. Serialized trust booleans are never authoritative. This is one V1 contract; there is no V2 evidence path.
- **HeadlessAi handoff:** an accepted report is carried as opaque, digest-bound context with the exact-run evidence reference. Repair turns require the prior completed turn, prior candidate SHA, accepted actionable report, and matching exact-run evidence.
- **Human approval:** approved proposals resume from their original durable HeadlessAi turn, revalidate current policy and a fresh narrow capability, and use durable Executing/Executed states. An interrupted Executing operation is indeterminate and is never replayed automatically.
- **Host composition:** ExecutionAgentTurnOrchestrator provides InvokeRepairAndRouteAsync for accepted CiAi feedback and ResumeApprovedAsync for explicit human-approved operations.

## Remaining before a live production demonstration

1. **Validate the new evidence-to-lifecycle bridge:** `PersistentWorkTaskCoordinator.ApplyAcceptedWorkflowEvidence` rebinds an accepted V1 packet to the persisted task, dispatch mapping journal, exact run, candidate branch/SHA, current validation attempt, lease, and persisted task timestamps. It appends the derived attempt to `JsonlWorkTaskRepairAttemptJournal` before invoking the existing `WorkTaskRepairDecisionPolicy`; exact redelivery is idempotent. `ExecutionCiAiWorkflowEvidenceAcceptanceService.AcceptAndApply` now composes the authenticated ingress result, verified artifact, independent provider observations, protected workflow bytes, durable packet staging, and persistent task transition into one host callback operation. The caller still supplies the authenticated ingress result, independent observations, active task lease, and host trust material; this is a composition boundary, not yet a deployed HTTP endpoint. The current PR #56 head completed the ADP Host Credential Contract build/test workflow successfully (312/312 existing tests) and Sith Policy passed. Those are the existing suite, not bridge-specific tests. Dedicated lifecycle tests and host registration remain required before treating this boundary as fully proven.
2. Implement and register a request-scoped OIDC/JWT authenticator for ICiAiArtifactNoticeAuthenticator. It must validate signature, issuer, audience, subject, scope, expiry, and sender-repository authorization.
3. Implement a GitHub provider observer that obtains run, exact job, and artifact metadata from authenticated provider API responses. Do not construct CiAiProviderSourceArtifactObservation from the report JSON.
4. Implement the authenticated provider artifact-download adapter, including safe handling of the provider's archive redirect and a separately pinned, credential-free storage-origin download.
5. Wire the ingress and approval endpoints into the selected host (ServerApp or another authoritative host), with explicit DI registrations and authorization policy.
6. Run a live proof using a real candidate commit and real GitHub Actions artifacts: fail → authoritative V1 evidence → diagnostic report → bounded HeadlessAi proposal → human approval → isolated candidate operation → exact-SHA green rerun → draft PR.
7. Reconcile repository branches to the two-branch standard (master and development) in one reviewed batch. No branch has been deleted as part of this work.

## Safety and release boundaries

- ciai.test-results.v1 remains diagnostic input. It does not authorize repository writes, merges, publication, or deployment.
- ciai.workflow-evidence.v1 and exact-run evidence are the sole authoritative CI/check-gate contract. No V2 evidence contract or fallback is supported.
- Repository operations require an explicit host capability and, where policy requires, a durable human approval.
- No PR merge, canonical-branch write, branch deletion, NuGet publication, release, or deployment is performed by this implementation work.
