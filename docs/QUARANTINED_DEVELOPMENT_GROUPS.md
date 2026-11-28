# Quarantined Development Groups

## Purpose

Autonomous planning may prepare future work without admitting that work to the active execution system. The review store therefore accepts **opaque serialized candidate material**, not inactive manifests.

A development group is the unit of human review. It can contain one or more proposed work definitions plus the supporting research, documentation, evidence references, and revision history needed to assess them. Group membership and revision identity are review metadata; neither makes the candidate executable.

## Representation boundary

Candidate payloads are byte streams produced and retained through the FSM_Serialization boundary. The review store treats the payload as opaque bytes and records, at minimum:

- stable development-group identity;
- immutable revision identity and SHA-256 digest of the exact bytes;
- exact byte length and serialization-format/version identifier supplied by the producer;
- producer/mandate/task/turn provenance and creation time;
- supporting research, documentation, and evidence references;
- prior revision/supersession links;
- review state, decision, authenticated approver, reason, and decision time;
- post-approval materialization and validation outcome.

The store must preserve the original bytes unchanged. It must not parse candidate bytes into manifest classes, expose manifest properties, or place candidate definitions on the active Kanban before approval.

FSM_Serialization provides byte-stream and pack/unpack contracts; it is not a general-purpose object-graph serializer or schema registry. The domain that owns the manifest definition must own its representation contract. Execution's quarantine layer stores bytes and does not invent that domain schema.

## Review lifecycle

```text
bounded planner output
  -> serialize candidate material
  -> append opaque bytes to an unapproved development group
  -> retain supporting material and immutable revision digest
  -> authenticated human reviews the group/revision
       -> reject: retain bytes and decision; never materialize
       -> approve exact revision/digest:
            -> host reads bytes through the approved FSM_Serialization contract
            -> manifest-owning domain extracts the definition
            -> host validates schema, identity, dependencies, scope,
               budget, repo admission, and current policy
            -> only validated manifest classes may be admitted
               to the active Kanban
```

Approval is bound to the exact group revision and digest. If the bytes, supporting material covered by the review decision, or revision identity changes, the prior approval does not apply. A new revision requires a new decision.

Approval authorizes a **materialization attempt**, not execution. Materialized definitions remain inert until the normal active-work admission and execution authorization gates succeed.

## Separation from the existing operation approval queue

The existing `HumanApprovalRequest` queue is for a specific structured operation proposal with bounded JSON arguments and an exact candidate SHA. It is not the development-group review store and must not be repurposed as a container for proposed sprint manifests.

In particular, do not encode a proposed sprint as `ArgumentsJson`, create a `HumanApprovalRequest` per future task, or represent unapproved candidate bytes as a manifest with an `Approved = false` property. The two workflows have different objects and authority boundaries:

- operation approval: review one already-typed, bounded operation request;
- development-group review: review opaque serialized candidate material before a manifest definition exists.

They may share authenticated identity, decision audit, and GUI infrastructure, but their persistence contracts and state machines remain distinct.

## Fail-closed invariants

1. Unapproved or rejected groups cannot be claimed, scheduled, dispatched, or executed.
2. No manifest class is instantiated from candidate bytes before an authenticated approval of the exact revision and digest.
3. Approval never bypasses deserialization errors, schema checks, dependency resolution, repo admission, scope checks, budget checks, or current policy.
4. A failed or interrupted materialization is recorded against the approved digest; it does not silently create active work.
5. Original bytes and their digest remain available after approval, rejection, supersession, and failed materialization.
6. Active Kanban contains only validated, admitted manifest-backed work; quarantined proposals do not count toward actionable task reserve.
7. A changed revision cannot inherit an earlier approval.
8. Public status projections may expose safe counts and lifecycle summaries, but candidate bytes, private research, identities, and authenticated review actions remain behind the host's access controls.

## Acceptance tests

- Store and retrieve arbitrary bytes without parsing or mutating them.
- Verify digest and length on write and read; reject mismatches.
- Group multiple candidate revisions and supporting references without admitting tasks.
- Reject decisions leave the group quarantined and never invoke a materializer.
- Approval for revision A cannot authorize revision B, even if the group identity is unchanged.
- Materialization is invoked only after authenticated approval of the exact digest.
- Deserialization or any host validation failure leaves the group non-active and records the failure.
- Only a successfully materialized and validated definition can be admitted to active Kanban.
- Restart/replay preserves original bytes, revision chain, review decision, approver, and materialization outcome.
- Quarantined candidates are excluded from actionable task-reserve counts.


## Persistence implementation notes

The current `JsonlQuarantinedDevelopmentGroupStore` is an append-only, single-process journal. It flushes each appended record to disk and validates sequence, ancestry, payload digest, supporting-reference digest, and decision/materialization binding during replay. It deliberately fails closed if a journal record is malformed or truncated; it does not silently discard a partial tail or attempt automatic repair.

The quarantine journal also caps each serialized candidate payload at 16 MiB before copying bytes or writing supporting artifacts. This bounds the JSONL/base64 record size and prevents an oversized candidate from causing partial supporting-object retention. Supporting artifacts retain their separate 16 MiB per-object and 64 MiB per-group limits.

The current implementation protects concurrent calls made through one store instance. It does **not** provide a cross-process writer lease or file lock. The host must therefore enforce a single writer for a journal path until a durable cross-process lease/locking strategy is implemented. Multiple independently constructed store instances must not write the same journal concurrently.

The JSONL journal retains the candidate byte stream and the supporting-artifact digest references. The companion `FileSystemQuarantinedSupportingArtifactStore` retains supporting research/document bytes as immutable SHA-256-addressed objects outside the journal. Use `CreateWithSupportingArtifacts` / `AddRevisionWithSupportingArtifacts` to insert those objects before creating a revision; the sorted digest references are included in `SupportingMaterialSha256`, which is itself bound into the human review decision. Use `GetApprovedReviewBundle` to retrieve the approved candidate together with every exact supporting object. Missing or corrupt objects fail closed and prevent the bundle from being returned. The store uses a 16 MiB per-object limit and the group-ingress API enforces at most 256 objects / 64 MiB aggregate, temporary-file writes followed by atomic non-overwriting moves, and digest verification on insertion and retrieval (including a second verification at the review-bundle boundary). It does not implement garbage collection: objects are intentionally retained, and any future collector must preserve every digest referenced by every retained revision or review decision.


The journal validator also treats review and materialization records as untrusted persisted input: replay validates the decision enum, exact SHA-256 encodings, approver/reason bounds, outcome-code/detail bounds, and non-default timestamps before applying either event. Revision creation and replay share the same metadata/reference validation rules. These checks protect the audit log from malformed records; they do not authenticate an approver by themselves—the authenticated host boundary remains responsible for establishing the identity before calling the store.

### Supporting-artifact store — implemented, host integration remains

The repository now includes the content-addressed artifact store and the quarantine-store integration described above. The JSONL journal remains the authority for group revisions and review decisions; the artifact store supplies immutable bytes addressed by SHA-256. A successful `GetApprovedReviewBundle` proves that the candidate and all content-addressed supporting objects covered by that revision's support digest were retrieved and verified together.

Remaining host work is to configure a durable artifact root, expose only the exact approved bundle to the authenticated review UI/materialization boundary, and apply retention/backup policy to both journal and artifact objects. There is deliberately no automatic garbage collector, no cross-process journal writer lease, and no built-in approver authentication in these storage classes. The authenticated host must establish reviewer identity before recording a decision and enforce single-writer journal ownership.

These are explicit implementation limits, not relaxations of the lifecycle invariants above. In particular, no host may interpret a recorded materialization success as active-work admission: the host must separately complete all current validation and admission gates.
