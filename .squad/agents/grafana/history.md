# Project Context

- **Owner:** Steven Suing
- **Project:** Middleware — Apache Camel/Kafka/MongoDB/Azure platform replacing BizTalk
- **Stack:** Grafana, Prometheus, provisioning-as-code (grafana/provisioning/)
- **Key principle:** All dashboards in source control as JSON; alerts only fire when a human needs to act; metrics naming: {service}_{domain}_{metric}_{unit}
- **Local dev:** Rancher Desktop (Docker)
- **Created:** 2026-05-25

## Learnings

## 2026-08-25 — Logic Apps Observability Strategy for Parallel Version (Decision #60)

- **Designed end-to-end observability for Azure Logic Apps parallel stack** — Grafana remains the single pane of glass (Azure Monitor data source for metrics, Log Analytics/App Insights for logs).
- **Correlation pattern:** explicit `correlationId` variable threading + custom `WorkflowCheckpoint` event emitted to App Insights at workflow start/end/error. Event name: `middleware.logic_apps.workflow_checkpoint` with properties (correlationId, workflowName, runId, businessKey, status).
- **Metrics aggregation:** Logic Apps metrics flow via Diagnostic Settings → Log Analytics → Grafana Azure Monitor data source. Surfacing RunsStarted, RunsCompleted, RunsFailed, RunSuccessLatency, ActionThrottledEvents per workflow.
- **Alert rules defined (5 total, P1/P2 severity):** run failure rate >5%/5m (P2), action throttling >10 events/5m (P1), no-runs-in-window (P2), sustained failures >0 for 15m (P1), latency p95 > SLA threshold (P2). Thresholds deliberately loose for initial rollout; to be tightened after baseline observations.
- **No Azure Monitor Workbooks fragmentation** — all Logic Apps telemetry and metrics integrated into existing Grafana instance alongside Prometheus/Camel/Kafka panels.
