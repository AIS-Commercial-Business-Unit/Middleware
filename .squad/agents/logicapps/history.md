# LogicApps — History

## Project Context (seeded 2026-08-25)

- **Project:** Middleware — dual-stack (Java + .NET) event-driven platform replacing BizTalk
- **My mission:** Build a NEW parallel version of the .NET stack where everything from the controller down is replaced by Azure Logic Apps (Standard). Logic Apps is both the API surface (HTTP trigger replaces ASP.NET Core controller) and the orchestration layer (replaces NServiceBus sagas/handlers). The old `dotnet/` version stays untouched and running.
- **Owner:** Steven Suing
- **Why this exists:** Steven wanted to evaluate Logic Apps as a NServiceBus + ServiceControl replacement, built with the same rigor as the original Java BizTalk-replacement effort: local-first testing, Terraform for deployment but gated behind local verification, small composable pieces (translated here as stateful orchestrator workflows + shared stateless child workflows).

## Key Decisions (from initial planning round, 2026-08-25)

- **Logic Apps Standard only** — Consumption has no local runtime; kills the local-first testing principle. Non-negotiable.
- **Logic Apps sits behind APIM** like every other service — no direct public exposure of the HTTP trigger.
- **No domain logic in workflow expressions** — anything beyond a simple condition or property mapping gets extracted to a callable Azure Function/thin HTTP endpoint. Logic Apps is orchestration-layer only, per Architect's ruling.
- **Composability model:** one stateful orchestrator workflow per migrated saga, calling shared stateless child workflows for cross-cutting concerns: `wf-checkpoint` (correlationId + App Insights checkpoint event, replaces Serilog entry/exit logging), `wf-validate-envelope`, `wf-error-handler`, `wf-kafka-publish`.
- **Observability:** no Serilog-equivalent SDK inside Logic Apps. Use `trackedProperties` + `x-ms-client-tracking-id` + Diagnostic Settings → same Log Analytics workspace as the rest of the platform. Emit a `middleware.logic_apps.workflow_checkpoint` custom event at workflow start/end/error for cross-hop correlation (Grafana's pattern). Grafana remains the single dashboard pane of glass via the Azure Monitor + App Insights data sources.
- **Local dev loop:** `docker compose up` (Kafka/Mongo/Grafana/Prometheus/Azurite) + `func start` natively alongside, pointed at the Dockerized Azurite. Prefer built-in connectors (run locally in-process); managed/Azure-hosted connectors don't run locally and need Architect+Azure sign-off before use.
- **Terraform exists but is apply-gated** — Platform wrote `infra/terraform/logic-apps.tf` + `modules/logic-apps-standard/` with `count = 0`. The gate only lifts after DevOps signs off that local testing (Functions Core Tools + Azurite, happy/error/timeout paths) passed, recorded in `.squad/decisions.md`.
- **Per-saga migration pattern:** (1) DotNet documents saga anatomy — message flow, state transitions, domain-logic classification; (2) I design the workflow (orchestrator + child workflow calls + Function stubs for domain logic); (3) Architect reviews for boundary compliance; (4) I implement + test locally; (5) QA verifies behavioral parity against the NServiceBus saga; (6) Platform lifts the Terraform gate.

## Open Questions (as of casting)

- Which saga is the Phase 1 pilot — pending Steven's answer.
- Directory structure: proposed `logic-apps/` at repo root, alongside `dotnet/` and `java/` — pending confirmation.
- Domain logic extraction target: new Azure Functions project vs. calling into existing .NET endpoints — pending decision (Functions is the cleaner recommendation, avoids new-stack dependency on old stack).

## Learnings

## 2026-08-25 — GetDocumentList Pilot Phase 1: Design, Implementation, & Bug Resolution (Decisions #67, #68, #69)

- **Produced comprehensive Workflow Design Document** — decomposition of GetDocumentList into 1 stateful orchestrator + 2 shared stateless helpers. Evaluated accumulator pattern options (A: polling ✅, B: webhook, C: Durable Functions); selected Option A (preserves SQL won-gate atomicity, avoids callback URL fragility).
- **Authored 4 workflow.json files:**
  - `wf-get-document-list` (Stateful): HTTP GET orchestrator, fan-out (AtWork + Mainframe branches), join with 25s deadline, 200/202 response routing
  - `wf-mainframe-document-accumulator` (Stateful): Fire-and-forget MQ send + 18s polling loop
  - `wf-checkpoint` (Stateless): Emits `middleware.logic_apps.workflow_checkpoint` to App Insights (HTTP POST to `/v2/track`)
  - `wf-error-handler` (Stateless): Standardized error response
- **Resolved clarifications C1 & C2:** 
  - C1 (dedup): Confirmed Option 3 (server-side check in Functions endpoint + orchestrator request-store check)
  - C2 (status endpoint): Assigned to new Azure Function `/api/functions/document-list-requests/{requestId}`
- **Discovery & bug fixes (10 total):**
  1. Type preservation: `@{expr}` coerces to String; bare `@expr` preserves native type — critical for Boolean/Array
  2. `variables()` not supported in `trackedProperties` — use trigger body or literals only
  3. `parameters()` requires `parameters.json` at runtime — use `appsetting()` instead
  4. `wf-checkpoint` fails locally (App Insights `/v2/track` unreachable) — stub for local dev
  5. Stateless/Stateful type switching requires Azurite wipe
  6. **partialResult type mismatch (CRITICAL):** String `"true"` ≠ Boolean `true` — orchestrator condition always failed → 202 partial path unreachable. FIXED by changing `"partial": "@{not(...)}"` to `"partial": "@not(...)"` (bare expression preserves Boolean).
  7–10. Configuration + tooling issues (Artemis credentials format, SQL port mapping, func CLI version crash, expression bundle constraints)
- **Key learning:** Logic Apps Standard expression bundle 1.170.43.0 has significant type coercion footguns. Documented 6 constraints as Decision #68 for team reference on future workflows.
- **What was NOT verified yet:** Child workflow invocation syntax, actionTimeout semantics, stateless-from-stateful call, ticks-based elapsed time, App Insights payload shape (all pending Functions app running on :7072 + end-to-end test)
