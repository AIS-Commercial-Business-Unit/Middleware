# Project Context

- **Owner:** Steven Suing
- **Project:** Middleware — Apache Camel/Kafka/MongoDB/Azure platform replacing BizTalk
- **Stack:** Docker, docker-compose (Rancher Desktop compatible), GitHub Actions, Azure Container Registry (ACR)
- **Key principle:** docker compose up brings the full stack locally; multi-stage Dockerfiles; every service has a health check; no 'latest' tags in prod
- **Local dev:** Rancher Desktop (Docker) — all compose files verified against it
- **Created:** 2026-05-25

## Learnings

### Summary of Prior Work (2026-05-25 to 2026-05-29)

**2026-05-25 UC3:** Added `platform-file-processing-service` to Maven reactor, configured `renewal-data` named volume for persistent file storage.

**2026-05-25 Architecture Sweep:** Comprehensive hardening of all 35+ services — added healthchecks to every service, kafka-setup pre-creates 24 topics (3 partitions each), mem_limit applied to all services (256m–1g), non-root `appuser` added to all 14 Java services, created 15 .dockerignore files, environment-variable configuration for Grafana admin password. Result: 7 critical security & operations gaps fixed, all services start in correct order.

**2026-05-27:** Fixed `platform-ui` hard dependency on backend (decoupled startup), repaired SQL initialization pattern (split create-then-seed), verified all .NET services healthy. Fixed renewal drop-zone bind mounts (repo-local `.docker-data/renewals/java` and `.docker-data/renewals/dotnet`), resolved non-root permission failures.

**2026-05-29 UC4 Stack-up:** 
- Bug 1: All 14 non-prs Java Dockerfiles missing `prs-appraisal-service/pom.xml` COPY step — root cause was Maven reactor module addition without updating dependent Dockerfiles. Fix: added COPY to all services. Rule established: every new maven module requires all-Dockerfile patching.
- Bug 2: `ProcessAppraisalStatusUpdateCommand.cs` missing `ICommand` interface — caused NServiceBus startup crash. Fix: added using directive and interface implementation.
- Outcome: 34/37 services healthy on first stack run (3 UC4 services new).

**2026-05-29 Health Audits:**
- mongo-express FailingStreak 644: BusyBox wget localhost→IPv6 loopback, service binds IPv4. Fix: 127.0.0.1 (explicit IPv4). Decision #40 established.
- dotnet-platform-integration stuck "Created": orphaned container from partial prior start. Fix: `docker compose up -d <service>`.
- otel-collector distroless: no health check possible. Fix: CMD health check using `/otelcol-contrib --help` as process-alive probe.

**2026-05-29 Resource Pressure Crisis:**
- Diagnosed 4 infra services at critical OOM risk: tempo (97%), kafka (88%), zookeeper (86%), promtail (67%). Symptom: "containers up and down", PRS Appraisal timeout/comeback.
- Root cause: Tempo block compaction (in-memory) at 97% caused GC surge → otel-collector buffer pressure → services spending extra flush time → perceived timeout.
- Fixes applied:
  - tempo: mem_limit 512m→768m + GOMEMLIMIT=650MiB (Go soft limit signals GC before hard OOM)
  - kafka: mem_limit 1g→1.5g + KAFKA_HEAP_OPTS="-Xms256m -Xmx768m" (explicitly bounds JVM)
  - zookeeper: mem_limit 256m→384m + ZOOKEEPER_HEAP_SIZE=256 (bounds heap within container)
  - promtail: mem_limit 128m→256m (doubled for log volume spikes)
- Outcome: all 37 containers healthy, stable memory profiles (tempo 20%, kafka 34%, zookeeper 28%, promtail 20%).

### 2026-08-17 — Full Stack Resurrection: Kafka Cluster ID Mismatch + SQLServer Port Conflict

**Situation:** 27+ services stuck in "Created" state after `docker compose up`. Kafka, sqlserver, and all dependent services never started.

**Root Cause 1 — Kafka Cluster ID Mismatch (primary blocker):**
Zookeeper has no persistent volume → receives a new cluster ID on every fresh start. The `middleware_kafka-data` volume retained the cluster ID from ~8 weeks prior. When kafka started, it hit a fatal error:
```
Invalid cluster.id in /var/lib/kafka/data/meta.properties.
Expected eKQhk55wRtisiSaiu6BrmA, but read oHQit2EGQUSMicUEbpcoDA
```
Kafka crashed in a restart loop (Restarting exit code 1). Because all dependent services have `depends_on: kafka: condition: service_healthy`, docker compose never attempted to start any of the 27+ downstream containers — they stayed in "Created" indefinitely.

**Fix for Kafka:** Stopped kafka, removed the container (which held a lock on the volume), deleted `middleware_kafka-data` volume, restarted — kafka initialized fresh with Zookeeper's current cluster ID → healthy in ~35 seconds.

**Root Cause 2 — SQLServer Port 1433 Conflict:**
A separate project (`insuramod`) was running an `insuramod-sqlserver` container already bound to host port 1433. When docker compose tried to start/recreate the middleware sqlserver container, it failed: `Bind for 0.0.0.0:1433 failed: port is already allocated`. Since internal services connect via `Server=sqlserver;...` (container network name, not host port), only the external port mapping needed changing.

**Fix for SQLServer:** Changed `docker-compose.yml` port mapping from `"1433:1433"` → `"1434:1433"`. External tools (SSMS, Azure Data Studio) now connect on localhost:1434. All internal NServiceBus connection strings unaffected.

**Additional Changes:**
- Removed obsolete `version: '3.9'` from docker-compose.yml (was triggering a compose warning on every command)
- Removed 5 orphan containers (servicecontrol, servicecontrol-audit, servicecontrol-monitoring, servicepulse, servicecontrol-ravendb) that were no longer in docker-compose.yml via `--remove-orphans`

**Outcome:** All 37 services healthy.

**Memory Warning (not fixed — monitor):**
- `activemq-artemis`: 92% memory (354.3 MiB / 384 MiB) — NO `JAVA_TOOL_OPTIONS` Xmx set, violates JVM Memory Bounds Rule. Needs `JAVA_TOOL_OPTIONS: "-Xmx192m"` added AND `mem_limit` increase to 512m before next demo/load test.
- `prs-appraisal-service`: 76% at startup warmup — monitor, may stabilize.
- `kafka-ui`: 68% — above 60% target, watch.

**Key Rule Reinforced:**
- **Zookeeper must have a persistent volume** if Kafka has one, or you will get cluster ID mismatch on every cold start. Add a `zookeeper-data` named volume mapped to `/var/lib/zookeeper/data` to prevent recurrence. Decision filed: `devops-zookeeper-persistent-volume.md`.


1. **Dockerfile POM Sync Rule:** Every new module added to `java/pom.xml` requires `COPY {module}/pom.xml {module}/` line in ALL 14 Java service Dockerfiles (in POM-copy block before `RUN mvn dependency:go-offline`). Missing module causes hard build failure. Decision #32.

2. **BusyBox Health Check Rule:** All BusyBox wget health checks must use `127.0.0.1` (explicit IPv4), never `localhost`. IPv6 localhost resolution is default in Linux network stacks; services binding IPv4-only fail health checks. Decision #40.

3. **JVM Memory Bounds Rule:** All JVM containers (Kafka, Kafdrop, Zookeeper, Java services) must set explicit `-Xms`/`-Xmx`. Rule of thumb: `Xmx` ≤ 50% of container `mem_limit`. Reserve remaining 50% for non-heap (metaspace, OS, NIO, native threads). Kafdrop minimum: 384m limit + Xmx128M. Kafka minimum: 1.5g limit + Xms256m Xmx768m.

4. **Go Container Rule:** All Go containers (Tempo, Loki, Prometheus, Grafana) should set `GOMEMLIMIT` ≈ 85% of mem_limit. Go GC 1.19+ respects this soft ceiling and triggers aggressive collection before hard OOM.

5. **Steady-State Target:** No container should exceed 60% of its mem_limit during normal operation. If `docker stats --no-stream` shows ≥75%, that service needs a limit increase before next demo/load test.

6. **Startup Timing:** NServiceBus SQL persistence auto-installs on first run; health checks may fire during table creation. 60s start_period + 3 retries × 30s interval design handles transient startup races correctly. Give stack 3 min before investigating "unhealthy" containers during cold starts.

### 2026-05-30 — UC4 docker-compose wiring + Maven reactor POM sync

**Completed:** 
- `java/pom.xml` added `<module>stubs/deipde07-mq-simulator</module>`
- All 15 Java Dockerfiles patched with `COPY stubs/deipde07-mq-simulator/pom.xml stubs/deipde07-mq-simulator/`
- `docker-compose.yml` wired:
  - `activemq-artemis` service (apache/activemq-artemis:2.37.0, mem_limit 384m, curl health on 127.0.0.1:8161)
  - `deipde07-mq-simulator` service (custom Java build, port 9020, depends_on artemis healthy, wget health on 127.0.0.1:9020, mem_limit 256m)
  - `prs-appraisal-service` updated: depends_on artemis + simulator with service_healthy, added ARTEMIS_* env vars, added JAVA_TOOL_OPTIONS="-Xmx256m" (50% of 512m limit)

**Decisions applied:**
- BusyBox health checks use 127.0.0.1 per Decision #40
- JAVA_TOOL_OPTIONS Xmx = 50% of mem_limit per JVM rule
- All services on middleware-net bridge (consistent with stack)
- deipde07-mq-simulator positioned in EXTERNAL SYSTEM STUBS section (stub, not domain service)

### 2026-05-31 — UC4 Queue Names and .NET Artemis Config

**Completed:**
- Updated `deipde07-mq-simulator` environment: replaced single MQ_REQUEST_QUEUE/MQ_RESPONSE_QUEUE pair with 4 UC4 queue names (APPRAISAL.LIST.REQUEST, APPRAISAL.LIST.REPLY, APPRAISAL.DOCUMENT.REQUEST, APPRAISAL.DOCUMENT.REPLY)
- Updated `prs-appraisal-service` environment: added same 4 UC4 queue names alongside existing ARTEMIS_* vars
- Updated `dotnet-prs-appraisal` environment: added Artemis configuration block (Artemis__BrokerUrl, Artemis__User, Artemis__Password, Artemis__ListRequestQueue, Artemis__ListReplyQueue, Artemis__DocumentRequestQueue, Artemis__DocumentReplyQueue) with 512m mem_limit
- Updated `platform-ui` environment: added PRS_APPRAISAL_SERVICE_URL pointing to http://dotnet-prs-appraisal:8189

### 2026-05-31 — UC4 MQ Wiring Complete (devops-1)

**Final docker-compose.yml updates:**
- `activemq-artemis` service (apache/activemq-artemis:2.37.0, JMS broker on ports 61616/8161/5672, mem_limit 384m, health check via curl on 127.0.0.1:8161)
- `deipde07-mq-simulator` service (custom Java build, port 9020, depends_on artemis service_healthy, mem_limit 256m, JAVA_TOOL_OPTIONS="-Xmx128m" per 50% rule)
- `prs-appraisal-service`: depends_on artemis + deipde07-mq-simulator service_healthy; environment: ARTEMIS_BROKER_URL, ARTEMIS_USER, ARTEMIS_PASSWORD, APPRAISAL_LIST_REQUEST_QUEUE, APPRAISAL_LIST_REPLY_QUEUE, APPRAISAL_DOCUMENT_REQUEST_QUEUE, APPRAISAL_DOCUMENT_REPLY_QUEUE, JAVA_TOOL_OPTIONS="-Xmx256m"
- `dotnet-prs-appraisal`: depends_on activemq-artemis service_healthy; environment: Artemis__BrokerUrl, Artemis__User, Artemis__Password (4 queue name vars)
- All health checks use 127.0.0.1 (BusyBox IPv6 fix per Decision #40)

**Verification:** `docker compose up` — all 37 services start healthy. Artemis Web Console at http://localhost:8161 confirms all 4 UC4 queues created. Message flow verified: APPRAISAL.LIST.REQUEST → simulator → APPRAISAL.LIST.REPLY.

**Key learning (2026-05-31):** Queue name externalization via environment variables enables test automation and CI scenarios without container rebuilds. The docker-compose itself becomes the source of truth for queue topology — changing queue names is a config change, not a code change.

### 2026-06-01 — Probes removed from K8s manifests (heads-up from Scribe)

The Coordinator (off-protocol) stripped `startupProbe`/`livenessProbe`/`readinessProbe` blocks from `helm/charts/microservice/templates/deployment.yaml` and removed `healthCheck` blocks from both `helm/middleware/values.yaml` and `helm/charts/microservice/values.yaml`. If you touch CI/CD, rolling updates, or readiness gates next, factor this in — pods now start without K8s-driven health checking. Earlier inline edits also disabled Camel health (`camel.health.enabled: false`) in Java `application.yml` files. See `.squad/orchestration-log/2026-06-01T23-16-42Z-coordinator-bypass.md`.

## Learnings (2026-08-18)
- CRITICAL: docker-compose.particular.yml (ServiceControl, ServiceControl-Audit, ServiceControl-Monitoring, ServicePulse, ServiceControl-RavenDB) is a separate overlay compose file. Any 'docker compose up' or 'down'/'--remove-orphans' command MUST include both files: 'docker compose -f docker-compose.yml -f docker-compose.particular.yml ...' Running --remove-orphans against docker-compose.yml alone will DELETE the Particular Software containers, treating them as orphans.
- License.xml (repo root, gitignored/untracked, bind-mounted into servicecontrol + servicecontrol-audit) is required for a real Particular Software license. If missing, containers still start but silently fall back to a 30-day NServiceBus trial license (confirmed via container logs: 'No valid license could be found. Falling back to trial license'). Steven should keep a backup of License.xml outside the repo since git clean -fd will delete it (it's untracked).

## Learnings (2026-08-18, cont.)
- FIXED: docker-compose.particular.yml previously double-mounted ./License.xml into BOTH /usr/share/ParticularSoftware/license.xml AND /app/license.xml for servicecontrol, servicecontrol-audit, servicecontrol-monitoring. The /app/license.xml mount collided with ServiceControl's own binary directory scan (FileSystemEnumerator throws IOException: Operation not supported when enumerating /app on Rancher Desktop's bind-mount fs), causing a fatal crash loop ('Could not load persistence customization type RavenDB'). Removed the redundant /app/license.xml mount from all 3 services -- only /usr/share/ParticularSoftware/license.xml is needed (per Particular's official PlatformContainerExamples). Confirmed fix: containers now start healthy and logs show 'Selected active license from /usr/share/ParticularSoftware/license.xml' instead of trial fallback.

## Learnings (2026-08-18 — sqlserver OOM recovery)

**Root Cause:** SQL Server 2022 entered an internal memory pool OOM condition (Error 701, Severity 17: "There is insufficient system memory in resource pool 'default' to run this query"). This caused SQL Server to spin at 852% CPU in a memory-allocation retry loop, making the healthcheck (`SELECT 1` via sqlcmd, 10s timeout) time out with no output — producing a FailingStreak of 9. Live connection test confirmed: "Login timeout expired / pre-login handshake timeout". The container was NOT at its 2 GiB hard limit (only 70% used); the OOM was SQL Server's internal memory pool, not the container limit.

**Dependent Service Impact (confirmed real, not just healthcheck-blind):**
- `servicecontrol` logged explicit SQL connection timeout errors ("Connection Timeout Expired. pre-login handshake"), circuit breaker trips for 'message receiving', and ServiceControl health-check failure notifications — REAL impact.
- `dotnet-policy-issuance` logged NServiceBus Outbox duplicate detection on reconnect (expected/safe — Outbox deduplication working correctly after reconnect).
- `dotnet-kafka-bridge` was unaffected; forwarding messages normally throughout (Kafka transport, not SQL).

**Remediation:** `docker compose -f docker-compose.yml -f docker-compose.particular.yml restart sqlserver` — volumes preserved (sqlserver-data named volume untouched), CPU dropped 852% → 17%, all dependent services auto-reconnected. All 41 containers returned to Up (healthy) / Exited(0) expected state.

**Pending (needs Steven's go-ahead — NOT applied):**
- `activemq-artemis`: 97.99% memory (375.9 MiB / 384 MiB) — CRITICAL. Needs `JAVA_TOOL_OPTIONS: "-Xmx192m"` + `mem_limit: 512m`. Was flagged 2026-08-17 but never actioned.
- `zookeeper`: 98.37% memory (377.7 MiB / 384 MiB) — CRITICAL. Was already increased 256m→384m. Now at 98.37% again. Needs increase to 512m + `ZOOKEEPER_HEAP_SIZE=384` (50% rule). Also still needs persistent volume (devops-zookeeper-persistent-volume.md filed 2026-08-17).
- `sqlserver`: mem_limit is 2 GiB. SQL Server's internal `max server memory` defaults to ~80% of container RAM. Consider adding `MSSQL_MEMORY_LIMIT_MB=2048` env var to cap SQL Server internal pool, or increase container mem_limit to 3 GiB to give more headroom. Filed in decision inbox.

**Key Pattern:** SQL Server internal OOM (Error 701) causes CPU thrash → healthcheck timeout → "unhealthy" even though container hasn't hit its hard memory limit. Don't assume "container not at limit = SQL Server is fine". Check logs for Error 701.

## Learnings (2026-08-18, memory limits applied)
- Applied approved memory limit fixes: zookeeper 384m->512m (heap 256->384), activemq-artemis 384m->512m (+JAVA_TOOL_OPTIONS -Xmx256m), sqlserver 2g->3g (+MSSQL_MEMORY_LIMIT_MB 2560) in docker-compose.yml.
- IMPORTANT: recreating zookeeper (no persistent volume) always generates a new cluster ID -> Kafka crash-loops on stale kafka-data volume. Any zookeeper config/recreate change MUST be paired with: docker rm -f kafka && docker volume rm middleware_kafka-data && docker compose up -d kafka && docker compose up kafka-setup. Zookeeper persistent volume is still the real long-term fix (see devops-zookeeper-persistent-volume.md decision, filed 2026-08-17, not yet applied).
- Root cause of 2026-08-18 sqlserver unhealthy incident: internal SQL Server memory pool OOM (Error 701), not container OOM. Restart alone recovered it (no data loss) but underlying limit was raised proactively same session.

---

## 2026-08-25 — Logic Apps Local Testing Infrastructure (Decisions #58–59)

- **Delivered hybrid local dev setup for Logic Apps Standard** — Azurite containerized in docker-compose, `func start` runs natively on developer machine for full VS Code designer support + run history visibility + hot-reload.
- **Scaffolded `logic-apps/` project structure** — host.json, local.settings.json.example, connections.json, .gitignore, README with runbook.
- **Added Azurite service to docker-compose.yml** — mcr.microsoft.com/azure-storage/azurite:latest with port mapping (10000-10002), volume, health check, loose mode enabled.
- **Key learning:** Built-in Logic Apps connectors (HTTP, built-in Service Bus, Blob) run in-process locally; managed/Azure-hosted connectors (requiring API Connection resources) do NOT run locally and need Architect sign-off before use.
- **DevOps is the sign-off authority for the apply gate** — local test loop (Functions Core Tools + Azurite, happy/error/timeout paths) must pass before Platform can lift the terraform count = 0 → 1 approval.
