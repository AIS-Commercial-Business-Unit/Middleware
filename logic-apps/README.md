# Logic Apps (Standard) — Local Development

This directory is the root of the Azure Logic Apps Standard project for the Middleware platform.
It replaces the controller-down orchestration layer (NServiceBus etc.) with Logic Apps Standard workflows.

## Prerequisites

| Tool | Version | Install |
|------|---------|---------|
| Azure Functions Core Tools | v4 | `npm install -g azure-functions-core-tools@4 --unsafe-perm true` |
| VS Code extension: **Azure Logic Apps (Standard)** | latest | VS Code Marketplace |
| Docker / Rancher Desktop | any | Required for compose stack |

## Running Locally

### 1. Start the shared infrastructure stack

From the repo root:

```bash
docker compose up
```

This starts Kafka, MongoDB, Grafana, Prometheus, and **Azurite** (Azure Storage emulator on ports 10000–10002). Azurite is what Logic Apps Standard uses for workflow state (run history, checkpoints) locally.

### 2. Copy and configure local settings

```bash
cp local.settings.json.example local.settings.json
```

The example already points `AzureWebJobsStorage` at `UseDevelopmentStorage=true`, which resolves to the Azurite instance started by `docker compose up`. No further changes needed for a basic local run.

### 3. Start the Logic Apps runtime

From this directory (`logic-apps/`):

```bash
func start
```

The Functions host loads all workflow definitions and listens (default: `http://localhost:7071`).

### 4. Trigger a workflow (HTTP trigger example)

```bash
curl -X POST \
  "http://localhost:7071/api/workflows/{workflow-name}/triggers/manual/invoke?api-version=2022-05-01" \
  -H "Content-Type: application/json" \
  -d '{"your": "payload"}'
```

### 5. Inspect run history

In VS Code: open the **Logic Apps (Standard)** sidebar > **Run History** — each run shows inputs, outputs, and step-by-step execution trace, all backed by the local Azurite instance.

## Workflow Design Conventions

See `.squad/agents/logicapps/charter.md` for:
- Workflow naming conventions
- How to wire connectors (built-in vs. managed)
- DDD/saga patterns expected by the platform
- GetDocumentList pilot design

## Notes

- `local.settings.json` is gitignored. Never commit it — it may contain real connection strings.
- `local.settings.json.example` is the committed template. Keep it up to date when adding new settings.
- **Built-in connectors** (HTTP, Service Bus built-in, Blob built-in) run in-process — no Azure needed locally.
- **Managed connectors** (blue icons in the designer) call real Azure. Use HTTP actions against local stubs for these in local/CI environments.
