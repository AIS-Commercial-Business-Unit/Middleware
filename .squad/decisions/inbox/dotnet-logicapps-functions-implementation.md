# DotNet Implementation Decisions — DocumentListFunctions Azure Functions Project

**Author:** DotNet  
**Date:** 2026-08-25  
**Scope:** New `logic-apps/functions/DocumentListFunctions/` project  
**References:** D-GDL-4 through D-GDL-7, C1 resolution, `dotnet-documentlist-saga-anatomy.md`

---

## 1. Project Placement and Structure

The project lives at `logic-apps/functions/DocumentListFunctions/` — a sibling to the `logic-apps/` Logic Apps Standard project, per the `logic-apps/README.md` structure and D-GDL-4's intent that this be independently deployable alongside the Logic Apps Standard workflows.

A separate `DocumentListFunctions.Tests/` project is at `logic-apps/functions/DocumentListFunctions.Tests/`.

The project targets **net8.0** (isolated worker model, Azure Functions v4) as specified in the task. It has its own build configuration and does **not** inherit `dotnet/Directory.Build.props` (which targets net10.0 and applies to the NServiceBus stack).

---

## 2. Artemis Adapter Reuse — No Changes to `dotnet-prs-appraisal`

The original `dotnet-prs-appraisal` files are **untouched**.

### ArtemisAdapter

`Infrastructure/Artemis/ArtemisAdapter.cs` is a verbatim copy of the original, with the namespace changed to `DocumentListFunctions.Infrastructure.Artemis`. The only functional reduction: document-request producer code is omitted (not needed for this project). All connection/reconnection/error-handling and lock patterns are identical.

### ArtemisListReplyListener → DocumentListArtemisReplyListener

A new `DocumentListArtemisReplyListener : BackgroundService` is created in this project. It:
- Has the **identical connection/reconnection loop** (same `while → try/catch → 5s retry` outer loop, same `consumer.Receive(1s) → ProcessMessageAsync` inner loop, same cleanup in `finally`).
- Has the **identical `ParseDocument` method** (same regex, same field mapping).
- **Differs only in `ProcessMessageAsync`**: instead of `_messageSession.Publish(new MainframeAppraisalListPartReceivedEvent...)`, it POSTs an `AccumulatorPartBody` JSON payload to `POST /api/functions/mainframe/accumulator/part` using a named `HttpClient` (`AccumulatorClient`).
- The endpoint URL base is configurable via `AccumulatorBaseUrl` in `local.settings.json` (default `http://localhost:7072`). In Azure, this resolves to the deployed Functions URL.

This approach satisfies D-GDL-5 ("reuse existing Artemis connection infrastructure") without any NServiceBus dependency in the new project.

---

## 3. MqSendInitiated Dedup (C1 Resolution — Option 3)

The `document_list_requests` MongoDB document now includes a `MqSendInitiated: bool` field (added in the Functions project's `MongoDocumentListRequestRepository`; the original repo in `dotnet-prs-appraisal` is unchanged).

`POST /api/functions/mainframe/send-list-request` (endpoint 6):
1. Calls `TrySetMqSendInitiatedAsync(requestId)` — an atomic MongoDB update `WHERE MqSendInitiated = false`.
2. If the update affects 0 rows (already true): logs a warning, returns 200 with `{ sent: false, reason: "duplicate" }`. No-op.
3. If the update affects 1 row (we won): calls `IArtemisAdapter.SendListRequest`, logs the EDA_FLOW event.
4. If Artemis throws: logs the error and returns 200 (non-fatal — matches the original saga's error handling: timeout path will handle empty mainframe results).

This implements C1 Option 3: the orchestrator workflow checks the request-store status. The dedup guard is in the Function, not in the workflow expression.

---

## 4. Persistence Decisions

| Store | What it holds | Decision |
|-------|--------------|----------|
| MongoDB (`document_list_requests`) | Request status, final merged documents, `MqSendInitiated` flag | Per D-GDL-6: remains MongoDB, not migrated to Cosmos DB |
| SQL Server (`dbo.mf_list_headers`, `dbo.mf_list_parts`) | Accumulator parts + won-gate state | Pre-existing SQL pattern; D-GDL-6 specifically refers to `document_list_requests`. Accumulator stays SQL. |

---

## 5. Accumulator Won-Gate Preservation

The SQL won-gate (`UPDATE … SET CompletedAt = … WHERE CompletedAt IS NULL`) is preserved verbatim in `AccumulatorRepository.TryCompleteListAsync`. The key invariant: `ExecuteNonQuery` returns 1 if and only if this caller won the race (exactly-once completion guarantee). This matches the original implementation.

New method `GetListStatusAsync` added (not in original) — needed by endpoint 8 for the polling loop without re-reading all documents.

---

## 6. EDA_FLOW Logging

Both the Artemis send (endpoint 6) and the reply listener use `_logger.LogInformation` with structured EDA_FLOW property names in the message template matching the participant IDs from the anatomy doc (`MainframeListAggregator`, `Mainframe`, `APPRAISAL.LIST.REQUEST`, `APPRAISAL.LIST.REPLY`). The Functions project uses `Microsoft.Extensions.Logging` structured logging (not Serilog), but the property names are consistent with the anatomy spec.

---

## 7. Unit Test Coverage

Two test files:

| Test class | What it covers |
|-----------|---------------|
| `MergeDocumentsTests` | 9 tests covering: empty inputs, AtWork-only, Mainframe-only, no-duplicates, duplicate key AtWork wins, case-insensitive dedup, multiple duplicates, date sort ascending, partial inputs |
| `AccumulatorWonGateTests` | 8 tests covering: partial arrival returns false, full arrival returns won+docs, second call after win returns false, 10 concurrent callers exactly-one-wins, idempotent part upsert, partial reads for timeout path, GetListStatus, isComplete after win |

The won-gate concurrent test uses `InMemoryAccumulatorRepository` (inner class in the test file) which implements the same conditional-set semantics using a lock, making the won-gate observable without a SQL database.

---

## 8. Route Prefix

`host.json` sets `extensions.http.routePrefix = "api/functions"` so all Function routes are served under `/api/functions/...` matching the contracts in `logicapps-getdocumentlist-workflow-design.md` section 4.
