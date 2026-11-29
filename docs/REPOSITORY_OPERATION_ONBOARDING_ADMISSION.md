# Candidate-SHA onboarding at the repository mutation boundary

## Purpose

A task's onboarding receipt and a later repository operation's onboarding receipt answer different questions.

- **Task admission** proves that the root `AgentOnboarding.md` at the task's immutable `BaseSha` satisfied CiAi's `ciai.agent-onboarding.v1` contract when the task was admitted.
- **Operation admission** proves that the same contract is eligible at the exact `CandidateSha` the repository operation will read or mutate.

A base-SHA receipt must never be reused as proof for a candidate write. The candidate may have advanced through an explicit, authorized commit.

## Enforcement sequence

1. The workflow proposes a bounded `RepositoryOperation` with repository, isolated `agents/` branch, and full candidate SHA.
2. `AuthorizedRepositoryOperationDispatcher` reloads the durable task and verifies repository identity.
3. For a governed repository, it calls the injected `IAgentOnboardingAdmissionVerifier` with `operation.CandidateSha`. The verifier reads only root `AgentOnboarding.md` at that immutable SHA and delegates interpretation to CiAi's pinned validator.
4. The dispatcher demands the existing lease-bound capability and writes a schema-v3 Pending audit record. That record includes the candidate-bound onboarding evidence; it contains no file content or credentials.
5. Under the per-task lifecycle reservation, the dispatcher re-reads the task, repeats candidate-SHA validation, compares the complete evidence value, and re-demands the capability.
6. The concrete `GitHubRepositoryOperationAdapter` independently requires its own trusted verifier for governed repositories. It revalidates before GitHub writes, including staged blob/tree/commit creation and branch creation.
7. Before a commit is created, the adapter freezes the exact staged batch, verifies every entry belongs to the same repository/branch/base SHA, rejects duplicate paths, and confirms the isolated branch still points to the exact base.
8. The adapter then requires `ICandidateIntroductionApprovalConsumer`. The consumer is a trusted host port, not a queue: it must authenticate the human-issued receipt, bind it to task, repository, base SHA, candidate branch, operation, and the complete sorted path/content-digest manifest, then atomically persist one-time consumption before returning. The manifest digest uses CiAi's canonical identity algorithm: ordinally sorted entries encoded as `path + NUL + lowercase content SHA-256`, newline-delimited and SHA-256 hashed. The consumer must resolve exactly one persisted candidate and verify the receipt's `CandidateId` and exact `AllowedPaths`; no match or ambiguous lookup is rejected. A missing consumer or mismatched consumption proof fails closed before GitHub tree/commit/ref writes.
9. Only after consumption does the adapter create the immutable Git tree and single-parent commit. Immediately before ref advancement it rechecks the branch tip and onboarding admission. Ref advancement is non-force. If the transport outcome is indeterminate while the branch remains at the base, the adapter does not retry the mutation: the approval remains consumed and the operation requires explicit reconciliation.
10. After exact ref/commit verification, the adapter records the resulting commit SHA against the consumed receipt. Only an explicit commit operation may advance the candidate SHA.

## Durable audit and replay

The JSONL operation journal uses schema v3 for candidate onboarding evidence. The Pending identity binds repository, candidate SHA, required root path, CiAi contract version, eligibility outcome, reason/failure code, and content digest. Terminal records must preserve the same evidence. Replay rejects governed v1/v2 records that have no candidate-specific admission evidence; it does not infer or backfill eligibility from task provenance.

A Pending operation after an ambiguous remote outcome remains pending for explicit reconciliation. It is never automatically replayed as a write. Candidate-introduction receipt consumption is a separate one-shot host authorization; it is not the same as task admission or structured operation approval. The dedicated JSONL consumption ledger rejects receipt/candidate replay, validates sequence and event ordering on restart, and records the resulting commit SHA. Re-recording the same SHA is idempotent; changing it is rejected. `GetUnresolvedOutcomes()` projects consumed receipts whose resulting commit has not yet been recorded, enabling manual reconciliation without replay.

## Trust boundaries

- CiAi owns the onboarding contract and parser.
- Execution owns task lifecycle, capability checks, serialization, and operation audit.
- The GitHub host owns credentials, repository allowlists, exact commit reads, and transport.
- Onboarding is untrusted repository data. It grants no capability, task scope, credential, CI authority, or human approval.
- CiAi workflow dispatch remains a separate coordinator boundary; this repository adapter does not dispatch workflows.

## Limits

This PR supplies `JsonlCandidateIntroductionApprovalConsumer` and an append-only JSONL one-shot consumption/outcome ledger. The concrete `ICandidateIntroductionApprovalReceiptAuthority` adapter from PR #50's quarantined human-review store remains outstanding; it must authenticate the human receipt and resolve exactly one persisted CiAi candidate before the JSONL consumer records consumption. The fake authority/consumer tests prove replay protection and exact binding at this boundary, not production receipt authentication. This is a deterministic host implementation and test surface, not proof of production credentials, a deployed authenticated host, or a live GitHub mutation. The host must supply a redirect-disabled HTTPS GitHub API client, a token provider scoped to its repository policy, and the trusted receipt authority. The JSONL journals are single-host durability primitives, not distributed coordination.
