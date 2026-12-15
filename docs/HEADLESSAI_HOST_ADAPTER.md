<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Execution HeadlessAi Host Adapter

## Purpose

`Execution.HeadlessAiHost` is the first concrete in-process adapter between Execution's lease-governed turn port and HeadlessAi's provider executor. It deliberately does not become a GitHub client, task scheduler, authorization service, or credential store.

The adapter maps a single Execution request into a versioned `HeadlessAiAgentTurnEnvelope`, creates one immutable `HeadlessAiAgentTurnRequest` snapshot, executes that exact snapshot once, and maps only the normalized result back to Execution. The raw provider response is not copied into Execution state.

## Build the source integration

The project references the HeadlessAi source checkout at `../../headlessai`. From the Execution repository root, place a checkout of HeadlessAi at `headlessai/` using the pinned commit recorded in the CI workflow, then run:

```bash
dotnet test tests/Execution.Workflow.Tests/Execution.Workflow.Tests.csproj --configuration Release
dotnet build src/Execution.HeadlessAiHost/Execution.HeadlessAiHost.csproj --configuration Release
```

This source integration keeps the repositories independently versioned and avoids requiring an unpublished NuGet package. The CI workflow checks out the exact HeadlessAi commit used for the adapter build. Updating that pin is an explicit compatibility change and must be verified against both repositories' tests.

## Compose the provider executor

The host constructs a `HeadlessAiProfile`, the selected provider adapter, an optional request-time header provider, and a shared `HttpClient`; it then supplies the resulting `HeadlessAiAgentTurnExecutor` to `HeadlessAiAgentTurnClient`.

Provider credentials are resolved by the host-side request-header provider at request time. Do not put secrets in profile settings, source control, prompts, evidence, task records, or model context. GitHub credentials are a separate host-side capability and are not part of this adapter.

## Run one real provider turn

The optional `Execution.HeadlessAiHost.Console` project is a manual smoke runner. It creates a local durable Execution task, claims it, transitions it to `Investigating`, and invokes one real OpenAI Responses API turn through the concrete adapter. It does not inspect or modify GitHub repositories, create commits, or dispatch CI.

Set these variables in the host process environment; never put the API key in command-line arguments, task data, prompts, or source control:

- `OPENAI_API_KEY` — provider secret, resolved at request time by the host header provider.
- `OPENAI_MODEL` — the model identifier enabled for the host's provider account.
- `EXECUTION_AGENT_PROMPT` — bounded task context to send to the provider. The legacy `FOUNDRY_AGENT_PROMPT` remains a fallback.
- `EXECUTION_AGENT_INSTRUCTIONS` — optional host instruction override; legacy `FOUNDRY_AGENT_INSTRUCTIONS` remains a fallback.
- `EXECUTION_DATA_DIR` — optional durable journal directory; legacy `FOUNDRY_DATA_DIR` remains a fallback. If neither is set, an existing `.foundry-host-data` directory is reused for migration continuity; otherwise the default is `.execution-host-data`.
- `EXECUTION_HOST_ACTION_TRUST_FILE` — optional issuer-to-PEM public-key trust file for signed host task-action receipts. If absent, host-action receipt verification is disabled and fails closed. The file contains public keys only; human authentication and private-key signing remain external host responsibilities.

From the Execution repository root, with the pinned HeadlessAi checkout at `headlessai/`, run:

```bash
dotnet run --project src/Execution.HeadlessAiHost.Console/Execution.HeadlessAiHost.Console.csproj -- \
  <task-id> <correlation-id> <owner/repo> <issue-number> \
  <base-sha> <candidate-sha> <feature-branch> <allowed-path>
```

Use a new task ID for each new task record in the same data directory. Supply full 40-character base and candidate SHAs and an isolated feature branch. The candidate SHA and allowed path are caller-supplied in this smoke runner; they are not yet independently verified by a trusted GitHub adapter. The prompt is the only task context sent to the model in this first provider smoke path, so include only the material the model is meant to reason about.

A successful run prints the normalized, provenance-bound result. It does not mean a patch was applied, CI passed, or a PR was created. The returned proposal remains untrusted and requires the later trusted-host GitHub and CiAi integrations.

## Safety properties

- Execution must already have validated the active lease and `Investigating` lifecycle before it calls the adapter.
- `Prepare` is local and side-effect-free; it validates and snapshots the exact request.
- `ExecuteAsync` rejects a prepared snapshot created for a different request instance.
- The executor receives the exact immutable snapshot whose fingerprint Execution records.
- HeadlessAi output is validated and mapped as untrusted proposal data; it grants no repository capability and causes no lifecycle transition.
- The adapter never exposes `RawResponse` to Execution.
- The adapter performs no retries, repository writes, branch operations, CI dispatch, PR creation, merge, release, deployment, or package publication.

## Current limit

This closes the compile-time Execution-to-HeadlessAi adapter gap and adds a manual host composition root in `Execution.HeadlessAiHost.Console`; the console project is built by CI. It does not yet prove a live provider invocation. Provision `OPENAI_API_KEY`, `OPENAI_MODEL`, and the bounded prompt in the host environment, then run the documented smoke command to verify one real turn. Trusted GitHub candidate operations, exact-candidate CiAi evidence delivery, bounded repair, and draft-PR handoff remain separate gates.

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="200" /></p>
