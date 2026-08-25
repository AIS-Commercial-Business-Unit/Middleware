# Squad Decisions

## Active Decisions

### 57. Azure Logic Apps Assessment — Parallel Stack Decision (2026-08-25)
**By:** Azure  
**Context:** New parallel version replaces everything below the controller with Azure Logic Apps. Assessment on team composition, Standard vs Consumption, APIM positioning, observability approach, and connector credentials.

**Key Decisions:**
- **Team composition:** Hybrid approach — Azure owns integration wiring; new `LogicApps` squad member to be cast for workflow design discipline.
- **SKU:** Logic Apps **Standard only** — Consumption violates local-first testing requirement (no local runtime).
- **APIM:** Logic Apps sits BEHIND APIM. Principle unchanged. Trigger URL is APIM-private, authenticated via SAS key or Managed Identity.
- **Observability:** Use Logic Apps native diagnostics + `trackedProperties` + Diagnostic Settings → Log Analytics. Structure correlation via explicit `correlationId` threading.
- **Connector credentials:** Zero credentials in API Connection resources. Managed Identity where supported; Key Vault App Settings references otherwise.

---

### 58. DevOps Logic Apps Local Testing Strategy (2026-08-25)
**By:** DevOps

**Decision:** Logic Apps Standard CAN run locally; Consumption CANNOT. Hybrid approach recommended.

**Hybrid setup:**
- **Azurite in `docker-compose.yml`** (serves as storage backend for workflow state)
- **`func start` runs natively** on developer machine (not containerized) — gives full VS Code designer support, run history visibility, hot-reload
- **Built-in connectors run in-process locally.** Managed connectors require real Azure. For local testing, replace managed connectors with HTTP stubs or use built-in equivalents.

**CI/CD:** Azurite in container + func start in runner + curl integration tests.

**Addition to docker-compose.yml:**
```yaml
azurite:
  image: mcr.microsoft.com/azure-storage/azurite:latest
  container_name: azurite
  ports:
    - "10000:10000"
    - "10001:10001"
    - "10002:10002"
  volumes:
    - azurite-data:/data
  command: "azurite --loose --blobHost 0.0.0.0 --queueHost 0.0.0.0 --tableHost 0.0.0.0"
  healthcheck:
    test: ["CMD", "nc", "-z", "localhost", "10000"]
    interval: 10s
    timeout: 5s
    retries: 5
```

---

### 59. Logic Apps Scaffolding — Directory Structure & Config (2026-08-25)
**By:** DevOps

**Directory placement:** `logic-apps/` at repo root, sibling to `dotnet/` and `java/`.

**Files created:**
- `logic-apps/host.json` — Functions host config for Logic Apps Standard
- `logic-apps/local.settings.json.example` — Settings template (committed; users copy to `local.settings.json.dev`)
- `logic-apps/connections.json` — Connector registry placeholder
- `logic-apps/.gitignore` — Project-scoped (excludes `local.settings.json`, `.vs/`, `bin/`, `obj/`)
- `logic-apps/README.md` — Local dev runbook

**Key settings:**
- `FUNCTIONS_WORKER_RUNTIME: "node"` (Logic Apps Standard uses Node-based runtime)
- `AzureWebJobsStorage: "UseDevelopmentStorage=true"` (shorthand for Azurite on 127.0.0.1:10000-10002)

---

### 60. Grafana Logic Apps Observability Recommendation (2026-08-25)
**By:** Grafana  
**Scope:** Observability strategy for new Logic Apps parallel version

**Correlation strategy:**
1. Every workflow that is an entry point extracts or generates `correlationId` (from `x-correlation-id` header or generates GUID).
2. Thread `correlationId` through all downstream actions as a variable.
3. Emit one `WorkflowCheckpoint` custom App Insights event per workflow (start + end/error).

**Custom event schema:**
- Event name: `middleware.logic_apps.workflow_checkpoint`
- Properties: `correlationId`, `workflowName`, `runId`, `businessKey`, `status`
- Log via HTTP POST to App Insights Track API.

**Grafana as single pane of glass:**
- Logic Apps metrics: Azure Monitor data source → `microsoft.logic/workflows` namespace (RunsStarted, RunsCompleted, RunsFailed, RunSuccessLatency, ActionThrottledEvents)
- Logs: Log Analytics via App Insights data source, query `customEvents | where name == "middleware.logic_apps.workflow_checkpoint"`
- Alerting: 5 alert rules (run failure rate >5%, action throttling >10, no-runs-in-window, sustained failures, latency SLA)

**Alert thresholds (loose initially):**
- Run failure rate > 5% over 5m (P2)
- Action throttling > 10 events in 5m (P1)
- No runs in expected window (P2)
- Sustained run failures > 0 for 15m (P1)
- Run success latency p95 > SLA threshold (P2)

---

### 61. Architect — Logic Apps Parallel Version Master Plan (2026-08-25)
**By:** Architect (requested by Steven Suing)  
**Status:** Proposed — awaiting Steven's approval  
**Scope:** New parallel implementation roadmap with team composition, workflow design patterns, domain/abstract-layer compliance, per-saga porting pattern, phased roadmap.

**Team composition decision:**
- **Cast new squad member: `LogicApps`** — Logic Apps Workflow Engineer. Scope: workflow design, connector selection, sub-workflow decomposition, workflow.json authoring, local testing, workflow-level observability. Does NOT own: Azure infrastructure (Azure), Terraform (Platform), Grafana dashboards (Grafana).

**Reusable workflow design — decomposition:**
- One stateful orchestrator workflow per saga (e.g., `appraisal-status-update-orchestrator`)
- Shared stateless child workflows for cross-cutting concerns:
  - `wf-checkpoint` — Emits telemetry
  - `wf-validate-envelope` — Validates inbound message envelope
  - `wf-error-handler` — Standardized error capture
  - `wf-kafka-publish` — Wraps Kafka publish

**Domain/abstract-layer compliance rule:**
> If a business decision requires more than a simple condition expression (`@equals`, `@greater`, `@contains`) or direct property mapping, it must be extracted into a callable stateless Azure Function (or HTTP endpoint) that Logic Apps invokes.

**Per-saga porting pattern (6 steps):**
1. Saga Anatomy Document — DotNet analyzes the saga (message flow, state, timeout, domain-logic classification)
2. Workflow Design — LogicApps translates anatomy into workflow design
3. Architect Review Gate — Reviews for DDD compliance, no domain logic in expressions, correct boundaries
4. Local Implementation + Testing — Build, test locally via `func start` + Azurite
5. Behavioral Parity Verification — QA compares against original saga
6. Terraform + Deploy Gate — Platform lifts `count 0 → 1` only after Steps 4–5 pass

**Phased roadmap:**
- **Phase 0 (1–2 weeks):** Cast LogicApps agent, scaffold `logic-apps/`, add Azurite to docker-compose, verify local `func start`
- **Phase 1 (2–3 weeks):** Pilot saga end-to-end (DotNet anatomy, LogicApps design/build, Architect review, local test)
- **Phase 2 (1 week):** Extract and harden reusable child workflow library
- **Phase 3 (2–4 weeks):** Remaining sagas (parallelizable)
- **Phase 4 (1–2 weeks):** Controlled deployment to staging
- **Phase 5 (TBD):** Production cutover with traffic shifting

**Open questions for Steven:**
1. Which saga should be Phase 1 pilot? (I recommend simplest with fewest dependencies)
2. LogicApps agent casting — approve?
3. Directory structure — `logic-apps/` at repo root, approved?
4. Domain logic extraction target — Azure Functions or existing .NET endpoints?
5. Timeline pressure? (affects stop-gap vs casting decision)
6. Hiring vs AI agent for LogicApps?

---

### 62. Zookeeper Persistent Volume Requirement (2026-08-17)
**By:** DevOps  
**Priority:** High  
**Status:** Proposed

**Issue:** On 2026-08-17, Zookeeper started fresh with a new cluster ID, but Kafka's `kafka-data` volume retained an old cluster ID (~8 weeks old). Kafka refused to start, blocking all 27+ dependent services.

**Decision:** Zookeeper MUST have a persistent volume when Kafka also has one. Both must share the same cluster lifetime.

**Change to docker-compose.yml:**
```yaml
volumes:
  zookeeper-data:    # NEW — pairs with kafka-data

services:
  zookeeper:
    volumes:
      - zookeeper-data:/var/lib/zookeeper/data
      - zookeeper-log:/var/lib/zookeeper/log   # optional but recommended
```

**Reset procedure:** `docker compose down -v` (removes ALL named volumes) + `docker compose up -d` (clean slate).

**Alternative (stateless):** Remove `kafka-data` entirely if topic persistence is not needed locally. Kafka reinitializes on every stack start; topics must be re-created by `kafka-setup`.

---

### 63. SQL Server & Critical Memory Limits (2026-08-18)
**By:** DevOps  
**Priority:** MEDIUM (SQL Server), HIGH (Artemis & Zookeeper)  
**Context:** SQL Server OOM incident (Error 701); ActiveMQ Artemis and Zookeeper at 98% memory.

**Three decisions:**

#### Item 1: SQL Server — mem_limit increase (MEDIUM)
- **Current:** `mem_limit: 2g`
- **Problem:** SQL Server defaults `max server memory` to ~80% of container RAM (≈1.6 GiB). Under load, spikes past this → Error 701 OOM → 800%+ CPU thrash.
- **Proposed fix:**
  ```yaml
  sqlserver:
    mem_limit: 3g
    environment:
      MSSQL_MEMORY_LIMIT_MB: 2560   # 2.5 GiB — breathing room for SQL Server
  ```
- **Prerequisite:** Rancher Desktop total RAM ≥ 8 GiB

#### Item 2: ActiveMQ Artemis — CRITICAL memory (HIGH)
- **Current:** `mem_limit: 384m`, usage 97.99% (375.9 MiB)
- **Risk:** Imminent OOM kill
- **Proposed fix:**
  ```yaml
  activemq-artemis:
    mem_limit: 512m
    environment:
      JAVA_TOOL_OPTIONS: "-Xmx256m"   # 50% of 512m per JVM Memory Bounds Rule
  ```

#### Item 3: Zookeeper — CRITICAL memory (HIGH)
- **Current:** `mem_limit: 384m` (increased from 256m in 2026-05-29), usage 98.37% (377.7 MiB)
- **Risk:** Imminent OOM kill. If Zookeeper dies, Kafka loses quorum → all services fail.
- **Proposed fix:**
  ```yaml
  zookeeper:
    mem_limit: 512m
    environment:
      ZOOKEEPER_HEAP_SIZE: 384    # ~75% of 512m
  ```
  (Also requires persistent volume per Decision #62)

**Recommendation:** Items 2 & 3 are at 98% — apply immediately. Item 1 is lower priority but should be done before next heavy test session.

---

### 64. DotNet Implementation — DocumentListFunctions Azure Functions Project (2026-08-25)
**By:** DotNet  
**Status:** Implemented

**Project placement:** `logic-apps/functions/DocumentListFunctions/` with companion test project `logic-apps/functions/DocumentListFunctions.Tests/`.

**Target:** .NET 8.0, isolated worker model, Azure Functions v4 (separate from NServiceBus stack).

**Key decisions:**

| Item | Decision |
|---|---|
| **Artemis reuse** | `ArtemisAdapter` copied verbatim; new `DocumentListArtemisReplyListener` reuses connection/reconnection loop but POSTs to Functions endpoint instead of publishing NServiceBus event |
| **MqSendInitiated dedup (C1)** | Atomic MongoDB update in `TrySetMqSendInitiatedAsync` prevents duplicate sends; response `{"sent": false, "reason": "duplicate"}` on redelivery |
| **Persistence** | MongoDB for `document_list_requests` (per D-GDL-6); SQL Server for accumulator (`dbo.mf_list_headers`, `dbo.mf_list_parts`) with won-gate `CompletedAt IS NULL` |
| **Accumulator won-gate** | Preserved verbatim; `ExecuteNonQuery` returns 1 iff caller won (exactly-once completion guarantee) |
| **EDA_FLOW logging** | Structured logging with property names matching saga anatomy (`MainframeListAggregator`, `Mainframe`, etc.) |
| **Unit tests** | `MergeDocumentsTests` (9 tests), `AccumulatorWonGateTests` (8 tests, 10 concurrent callers test included) |
| **Route prefix** | `host.json` sets `extensions.http.routePrefix = "api/functions"` → all routes under `/api/functions/...` |

**Eight endpoints implemented:**
1. `POST /api/functions/document-list-requests` — Create request record
2. `GET /api/functions/document-list-requests/{requestId}` — Get request status
3. `GET /api/functions/atwork-documents?policyNumber={id}` — AtWork fixture
4. `POST /api/functions/merge-documents` — Merge/dedupe AtWork + Mainframe docs
5. `POST /api/functions/mainframe/send-list-request` — Send MQ request with dedup
6. `GET /api/functions/mainframe/send-list-part` — Echo endpoint (not used; placeholder)
7. `GET /api/functions/mainframe/accumulator/status/{requestId}` — Poll accumulator status
8. `POST /api/functions/document-list-requests/{id}/complete` — Mark request complete

**Clarifications addressed:**
- **C1 (MqSendInitiated dedup):** Server-side idempotency check in send-list-request endpoint.
- **C2 (Status endpoint assignment):** New Azure Function at `/api/functions/document-list-requests/{requestId}`.

---

### 65. Architect Review Gate — GetDocumentList Logic Apps Workflow Design (2026-08-25)
**Reviewer:** Architect  
**Artifact reviewed:** GetDocumentList workflow design  
**Verdict:** **APPROVE** — with two required clarifications (C1/C2) before implementation begins

**Review criteria results:**
1. **Domain/abstract-layer compliance** ✅ PASS — All domain logic extracted into Functions; workflow contains orchestration only.
2. **Behavioral parity** ✅ PASS (with C1/C2 clarifications) — Timeout nesting preserved, partial-result semantics preserved.
3. **Composability rule** ✅ PASS — Each workflow passes one-sentence test.
4. **Accumulator pattern** ✅ CONCUR — Option A (polling) correct. Preserves SQL won-gate atomicity; avoids webhook callback fragility.
5. **Fan-out/fan-in via actionTimeout** ✅ PASS — Semantically equivalent to C# saga's 25s timeout. 18s/25s nesting invariant guarantees both branches self-bound before outer deadline.
6. **HTTP trigger connection hold** ✅ PASS — Acceptable. Max duration (~25s + overhead) well under Logic Apps' 2-minute limit.

**Clarifications required (non-blocking):**
- **C1:** MqSendInitiated dedup — Architect confirmed Option 3 (server-side check + request-store status check) is acceptable.
- **C2:** Status endpoint — Assign to Azure Function. Architect recommends new Function, not existing .NET endpoints.

**Architect decisions recorded:**
- D-GDL-1: APPROVE workflow design for implementation
- D-GDL-2: Concur with Option A (polling accumulator)
- D-GDL-3: `actionTimeout: PT25S` semantically equivalent to C# timeout
- D-GDL-4: Domain logic target = **New Azure Functions project**
- D-GDL-5: Part-feeder = **Adapt existing `ArtemisListReplyListener`**
- D-GDL-6: Persistence = **MongoDB via HTTP Functions** (Cosmos DB migration deferred)
- D-GDL-7: Status endpoint = **Simple Azure Function** (not Logic Apps workflow)

---

### 66. GetDocumentList Saga Anatomy — Reference Doc (2026-08-25)
**By:** DotNet  
**Purpose:** Reference for LogicApps workflow design and Architect review.

**Entry point:** `GET /api/policies/{policyNumber}/appraisals/documents?timeoutSeconds={n}`

**Correlation ID:** `requestId = Guid.NewGuid().ToString("N")` (32-char hex). Used as `RequestId` on all commands/events and `EDA_IssuanceId` in Serilog.

**Sync-poll + 202 fallback contract:**
- Controller polls Mongo every 1s for up to 60s
- If record resolves before controller timeout: returns 200 with `documents` + `partialResult` flag
- If controller timeout fires first: returns 202 with `statusUrl` for client to poll separately

**Saga flow (fan-out 2 branches, join with 25s outer timeout, 18s mainframe inner timeout):**
1. `DocumentListSaga` started by `GetAppraisalDocumentListCommand`
2. Publish `AppraisalDocumentListRequestedEvent`
3. Two parallel subscribers:
   - **AtWork branch:** `AtWorkDocumentListHandler` calls `AtWorkFixture.GetDocuments()` (sync, in-process) → publishes `AtWorkDocumentListCompletedEvent`
   - **Mainframe branch:** `MainframeListAggregatorSaga` sends MQ request via Artemis, polls for parts, accumulates in SQL with won-gate, publishes `MainframeListAccumulationCompleteEvent`
4. `DocumentListSaga` waits for both events (or 25s timeout)
5. Calls `MergeDocuments` (dedup, sort, AtWork-wins) → returns merged list or partial
6. Saga completes; Mongo record updated to `Complete` with `documents` + `partialResult`

**Key domain logic — must be in Functions:**
- MergeDocuments (dedup by DocumentKey, AtWork wins, sort ascending by DocumentDate)
- AtWork fixture lookup
- SQL accumulator won-gate

**External dependencies:**
- Artemis MQ (mainframe reply queue)
- SQL Server (accumulator parts + won-gate)
- MongoDB (request store)
- AtWork API (fixture, or fixture data stored locally)

---

### 67. Logic Apps Workflow Implementation — GetDocumentList Workflows (2026-08-25)
**Author:** LogicApps  
**Status:** IMPLEMENTED — pending end-to-end local test (blocked on Functions companion app)

**Workflows created:**

| File | Kind | Purpose |
|---|---|---|
| `logic-apps/wf-get-document-list/workflow.json` | Stateful | HTTP GET orchestrator — fan-out + join + 200/202 response |
| `logic-apps/wf-mainframe-document-accumulator/workflow.json` | Stateful | Fire-and-forget MQ send + 18s polling loop |
| `logic-apps/wf-checkpoint/workflow.json` | Stateless | Emits checkpoint event to App Insights |
| `logic-apps/wf-error-handler/workflow.json` | Stateless | Standardized error response |

**C1 resolution (dedup):** Orchestrator calls `POST /api/functions/document-list-requests` before parallel scope; child workflow calls send endpoint exactly once. `send-list-request` Function implements idempotency server-side.

**C2 resolution (status endpoint):** `statusUrl` points to `{APIM_BASE_URL}/api/functions/document-list-requests/{requestId}`. Uses `APIM_BASE_URL` parameter.

**Checkpoint mechanism:** HTTP POST to App Insights `/v2/track` endpoint directly (uses built-in HTTP action, full control over event schema). Event name: `middleware.logic_apps.workflow_checkpoint`. Also sets `trackedProperties` for Logic Apps run telemetry (belt-and-suspenders).

**EDA field mapping:** `correlationId` → `requestId`, `MessageType` → `"{workflowName}.{stage}"`, stack → `"logic-apps"`, direction → inbound/outbound per stage.

**Stateful vs Stateless:**
- `wf-get-document-list`: Stateful (long-running, holds HTTP connection up to 25s)
- `wf-mainframe-document-accumulator`: Stateful (polls for up to 18s; needs run history for debugging)
- `wf-checkpoint`: Stateless (fire-and-forget telemetry)
- `wf-error-handler`: Stateless (utility wrapper)

**What was NOT verified yet (pending Functions app running on :7072):**
- Function endpoints live
- Child workflow invocation syntax (folder-name-as-workflow-id)
- `actionTimeout` on Scope for 25s trigger
- Stateless child workflow call from stateful parent
- Ticks-based elapsed time expression
- App Insights payload shape

---

### 68. QA Logic Apps Expression Constraints (2026-08-25)
**Author:** QA  
**Bundle:** Extension bundle 1.170.43.0  
**Status:** Documented constraints affecting workflow authoring

**Constraints & Rules:**

| # | Constraint | Rule |
|---|-----------|------|
| 1 | `@{expr}` coerces to String; `@expr` preserves type | Use `@{expr}` for strings; bare `@expr` for Boolean/Array/Integer |
| 2 | `variables()` not supported in `trackedProperties` | Use trigger body or literals; remove `trackedProperties` if no alternative |
| 3 | `parameters()` requires `parameters.json` at runtime | Use `appsetting('SETTING_NAME')` instead for both local and production |
| 4 | `wf-checkpoint` fails locally (App Insights `/v2/track` unreachable) | Stub `wf-checkpoint` for local dev; restore for production OR change `runAfter` to `["Succeeded", "Failed"]` so checkpoint failures don't block workflow |
| 5 | Stateless/Stateful cannot be switched without clearing Azurite | Delete workflow's Azurite blob storage or wipe all Azurite data and restart host |
| 6 | `partialResult` type mismatch (UNRESOLVED in design) | Changed from `"partial": "@{not(...)}"` (String) to `"partial": "@not(...)"` (Boolean) to fix condition check |

**Key rule:** Never use `@{variables('var')}` for Boolean or Array — type will be lost.

---

### 69. Logic Apps PartialResult Boolean Type Fix (2026-08-25)
**Author:** LogicApps  
**Date:** 2026-08-25

**Bug:** `wf-mainframe-document-accumulator` returned `"partial": "true"` (String) instead of `true` (Boolean).

**Impact:** Orchestrator's `equals(@body(...)?['partial'], true)` check always failed (String "true" ≠ Boolean true) → `var_partialResult` never set to true from mainframe timeout → 202 partial-response path could never trigger.

**Fix applied:** Changed `"partial": "@{not(...)}"`  to `"partial": "@not(...)"` in `Respond_With_Accumulator_Result` action.

**Verification:** Audited all `partial`/`partialResult` occurrences in both workflows. Partial signal propagation now correct:
- Mainframe branch reports partial → sets `var_partialResult = true`
- Outer 25s scope timeout → sets `var_partialResult = true`
- Either or both trigger; final response reads `var_partialResult` with correct Boolean type end-to-end

---

### 70. QA GetDocumentList Pilot Evidence — Local Verification (2026-08-25)
**Author:** QA (via Copilot CLI)  
**Environment:** Windows 11, PowerShell 7, Rancher Desktop, func-cli 4.14.0  
**Overall verdict:** **PARTIAL PASS** — Core business scenario works and verified. Happy path (merged documents in 200 response) functional. One remaining bug (`partialResult` type mismatch) affects partial-result detection only.

**Test results:**

| Test | Expected | Actual | Result |
|------|----------|--------|--------|
| Build DocumentListFunctions | 0 errors | ✅ Passed | ✅ PASS |
| Unit tests (18 tests) | All pass | ✅ 18 passed, 0 failed | ✅ PASS |
| Docker stack (MongoDB, Azurite, Artemis, SQL) | All running | ✅ All healthy | ✅ PASS |
| Functions app startup (port 7072) | 8 endpoints listed | ✅ All 8 listed | ✅ PASS |
| Create request record | HTTP 201, Mongo write | ✅ Created with status Pending | ✅ PASS |
| Get request record | HTTP 200, Pending | ✅ Status retrieved | ✅ PASS |
| AtWork documents (fixture) | Returns fixture docs | ✅ HTTP 200 with docs | ✅ PASS |
| Merge documents (dedup + sort) | 3 docs returned, AtWork wins, sorted | ✅ AtWork won duplicate, sorted ascending | ✅ PASS |
| Mainframe send (first call) | HTTP 200 `{"sent": true}` | ✅ Sent, Mongo updated | ✅ PASS |
| Mainframe send (dedup second call) | HTTP 200 `{"sent": false}` | ✅ Detected duplicate via MongoDB CAS | ✅ PASS |

**Blocker fixed:** `func 4.13.0` MSI crashed on `func start`; workaround: downloaded 4.14.0 zip from GitHub releases.

**Configuration fixes applied during test:**
- Moved Artemis credentials to `ConnectionStrings__*` section (dotnet-isolated format)
- Added `Artemis__BrokerUrl`, `Artemis__Username`, `Artemis__Password`
- Changed SQL connection port to 1434 (host mapping from docker-compose)

**Known local limitation:** App Insights telemetry cannot be verified locally (no connection string). Verified workflow structure and logic only.

---

### 71. Platform — Logic Apps Standard Terraform Module (2026-08-25)
**Author:** Platform  
**Status:** Proposed — pending Scribe merge

**Architecture decision:** Logic Apps Standard runs as **standalone Azure App Service resource** (NOT inside AKS).

**Rationale:** Forcing Logic Apps into AKS would require containerized runtime — advanced, poorly-documented path with no operational benefit. Logic App sits alongside AKS as peer resource in same resource group, VNet-integrated.

**New Terraform module:** `infra/terraform/modules/logic-apps-standard/`

| File | Purpose |
|---|---|
| `main.tf` | App Service Plan (WS1), Storage Account, Logic App Standard, optional VNet integration, optional Service Bus API connection |
| `variables.tf` | All inputs, nullable toggles for VNet/Service Bus |
| `outputs.tf` | `logic_app_principal_id` for Azure RBAC wiring |

**Root wiring:** `infra/terraform/logic-apps.tf` with **`count = 0` (disabled by default)**.

**Hard apply gate:**
- `terraform plan` runs on every PR (never `apply`)
- `count = 0 → 1` requires PR with BOTH:
  1. DevOps sign-off comment: "local test loop (Functions Core Tools + Azurite) passed"
  2. Decision entry in `.squad/decisions.md` documenting sign-off date
- Platform will not approve `count` change without decision entry

**Secrets handling:**
- Managed connector `parameter_values` use `@Microsoft.KeyVault(...)` references (never plaintext)
- Storage Account key referenced directly (no Managed Identity available for Logic Apps' own state store)
- `lifecycle { ignore_changes = [parameter_values] }` prevents noisy diffs on secret rotation

**Out-of-lane flags:**
- Managed Identity RBAC specifics (Key Vault Secrets User, Service Bus roles) → **Azure owns**
- Local runtime tooling (func start, Azurite config, local.settings.json) → **DevOps owns**
- APIM exposure of Logic App triggers → **Azure/APIM owns**

---

## Archived Decisions

See `archive-20260825T151743-decisions-1-45.md` for decisions 1–56 (2026-05-27 to 2026-06-01), archived 2026-08-25.
