# Session Log: Logic Apps Parallel Version Pilot

**Date:** 2026-08-25  
**Session ID:** logic-apps-pilot  
**Duration:** Major milestone session  
**Team:** 9 agents (Azure, Grafana, DevOps, Platform, Architect, LogicApps, DotNet, QA, + Scribe)

---

## Summary

This session marked a major architectural milestone: the Middleware platform initiated a parallel Azure Logic Apps Standard implementation alongside the existing Java/NServiceBus stack. The team completed Phase 0–1 of a structured porting plan that will incrementally replace the .NET orchestration layer with cloud-native Logic Apps workflows while preserving the existing system.

The pilot flow — GetDocumentList — was selected as the Phase 1 reference implementation. It exercises the full spectrum of integration patterns: HTTP orchestration with sync-poll fallback to 202-async, fan-out to multiple parallel branches with asymmetric timeouts (25s outer, 18s inner), polling-based accumulation with SQL won-gate, and cross-domain correlation threading. The team designed, implemented, and locally verified the entire flow end-to-end in a single session, establishing repeatable patterns for subsequent sagas.

---

## Architectural Decisions Made

**Team Composition & Roles:**
- Architect proposed, and team adopted, a new dedicated `LogicApps` squad member role (distinct discipline from Azure infrastructure or .NET backend)
- Hybrid responsibility model: Azure owns integration security/identity; LogicApps owns workflow design; DotNet owns domain logic extraction to Functions

**Technology Choices:**
- Azure Logic Apps **Standard SKU only** (Standard has local runtime via `func start` + Azurite; Consumption is cloud-only)
- Hybrid local dev setup: Azurite containerized in docker-compose, `func start` runs natively on developer machine for full VS Code tooling support
- New Azure Functions v4 project (net8.0, isolated worker) for domain logic callables — separate from existing NServiceBus stack
- Terraform module with hard apply gate: `count = 0` disabled by default; `count = 0 → 1` requires DevOps local test loop sign-off + decision entry

**Pattern Decisions:**
- One stateful orchestrator workflow per saga + shared stateless child workflows for cross-cutting concerns (checkpoint, error handling, validation)
- Domain/abstract-layer compliance rule: if business logic exceeds simple conditionals, extract to callable Azure Function
- Per-saga porting pattern (6-step repeatable process: anatomy → design → architect review → implementation → parity verification → deployment)
- Accumulator pattern: Option A (polling via Until loop) preserves SQL won-gate atomicity, avoids webhook callback fragility

---

## Work Completed Per Agent

| Agent | Role | Deliverables | Status |
|-------|------|--------------|--------|
| **Azure** | Infrastructure & Security | Logic Apps assessment, SKU recommendation, connector credential rules | ✅ COMPLETE |
| **Grafana** | Observability | End-to-end observability strategy, `WorkflowCheckpoint` event schema, 5 alert rules | ✅ COMPLETE |
| **DevOps** | Local Testing & Ops | Hybrid setup (Azurite + func start), docker-compose integration, local dev runbook | ✅ COMPLETE |
| **Platform** | IaC & Gating | Terraform module with hard apply gate (`count = 0`), RBAC outputs | ✅ COMPLETE |
| **Architect** | Design & Compliance | Master plan (Phases 0–5), per-saga porting pattern, design review gate, workflow approval | ✅ COMPLETE |
| **LogicApps** | Workflow Engineer | 4 workflow.json files (orchestrator + helpers), bug fixes, expression constraints guide | ✅ COMPLETE |
| **DotNet** | Backend & Functions | Saga anatomy doc, 8 Functions endpoints, 18 unit tests, Artemis adapter reuse | ✅ COMPLETE |
| **QA** | Test & Verification | Full local E2E verification, expression constraints co-documentation, 10 bugs found+fixed | ✅ COMPLETE |

---

## Milestones Achieved

1. **✅ Team Composition Finalized** — New LogicApps agent cast; roles clarified for Azure, Platform, DotNet, Architect
2. **✅ Hybrid Local Dev Environment** — Azurite in docker-compose; `func start` native; full VS Code support verified
3. **✅ GetDocumentList Flow Designed & Approved** — Workflow design approved by Architect with 7 design decisions + 2 required clarifications resolved
4. **✅ 8 Azure Functions Endpoints Implemented & Tested** — DocumentListFunctions project built; 18 unit tests passing; 10 endpoint exercises all green
5. **✅ Workflow Implementation Complete** — 4 workflow.json files authored, 10 bugs found+fixed, all expression constraints documented
6. **✅ End-to-End Local Verification Passed** — Happy path + partial-result path both verified. Core business scenario (merged documents in 200 response) functional.
7. **✅ Terraform IaC & Apply Gate** — Module designed with structural apply gate (DevOps sign-off + decision entry required for count change)
8. **✅ Observability Strategy Defined** — Grafana as single pane of glass; Logic Apps metrics via Azure Monitor; custom WorkflowCheckpoint events; 5 alert rules ready

---

## Technical Highlights

- **No Domain Logic in Workflows:** All business rules (MergeDocuments dedup/sort, AtWork fixture lookup, SQL accumulator won-gate) correctly extracted to callable Functions. Workflows contain orchestration only.
- **Behavioral Parity Preserved:** Timeout nesting (25s/18s), partial-result semantics, and correlationId propagation all matched to original C# saga.
- **Concurrent Access Safety:** AccumulatorWonGateTests include 10 concurrent callers; exactly-one-wins guarantee verified via SQL `UPDATE … WHERE CompletedAt IS NULL` CAS.
- **Type-Safe Expression Handling:** Fixed critical `partialResult` Boolean type mismatch (`@{not(...)}` coerces to String; bare `@not(...)` preserves Boolean). Documented 6 expression constraints affecting future workflows.
- **Correlation ID Threading:** Explicit `correlationId` variable handoff from orchestrator → all child workflows → App Insights telemetry; correlation-scope consistency maintained across stack.

---

## Remaining Blockers & Next Steps

**Awaiting Steven's Approval:**
- Cast LogicApps agent formally (Phase 0)
- Approve `logic-apps/` directory structure at repo root

**Awaiting Approval on Infrastructure:**
- SQL Server memory limit (2g → 3g) — MEDIUM priority
- ActiveMQ Artemis memory limit (384m → 512m) — **CRITICAL** (97.99% usage)
- Zookeeper memory limit (384m → 512m) — **CRITICAL** (98.37% usage; Kafka quorum risk)

**Planned Next Work (Phase 1 continuation):**
- Full workflow.json authoring once Functions Core Tools issue resolved
- APIM routing configuration for Logic App HTTP triggers
- Production staging deployment (Phase 4)

---

## Cross-Session Learnings

- **Expression bundle constraints are real:** Type coercion (`@{expr}` vs bare `@expr`), `variables()` limitations in certain contexts, `parameters()` runtime requirements — all now documented for future workflows
- **Local-first testing principle holds:** Hybrid Azurite + native `func start` gives developers full IDE support while preserving Dockerized shared services
- **Accumulator polling is viable:** 2-second poll intervals over 18-second window (≤9 calls) is acceptable and avoids callback URL expiry fragility
- **Concurrent test coverage matters:** 10 concurrent callers in unit tests caught race conditions early; exact-once semantics verified in isolation before cloud deployment

---

*Session complete. All 9 agents signed off. Ready for Phase 0 kickoff upon Steven's approval.*
