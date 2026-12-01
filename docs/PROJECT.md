# AlwaysOn v2 - Project Walkthrough

> Multi-region active-active Orleans reference architecture on AKS with Cosmos DB, Aspire local dev, and health model observability.

---

## Live Applications

| App | URL | Description |
|-----|-----|-------------|
| **HelloOrleons** | [hello.alwayson.actor](https://hello.alwayson.actor) | Simple Orleans counter — minimal silo example |
| **HelloAgents** | [agents.alwayson.actor](https://agents.alwayson.actor) | Multi-agent chat with Azure OpenAI + Orleans streaming |
| **GraphOrleons** | [events.alwayson.actor](https://events.alwayson.actor) | Event-driven graph/component model with Event Hub archival |
| **DarkUxChallenge** | [darkux.alwayson.actor](https://darkux.alwayson.actor) | Accessibility-first UX challenge SPA |

---

## Architecture Overview

```mermaid
graph TB
    Users((Users)) -->|SSE live push| FD[Azure Front Door<br/>fd-alwayson]

    FD --> CUS[Stamp: centralus<br/>aks-alwayson-centralus-001]
    FD --> SEC[Stamp: swedencentral<br/>aks-alwayson-swedencentral-001]

    subgraph CUS_APPS[Central US Stamp]
        CUS --> HO1[HelloOrleons]
        CUS --> HA1[HelloAgents<br/>SSE live chat]
        CUS --> GO1[GraphOrleons<br/>SSE live graph]
        CUS --> DX1[DarkUxChallenge]
        HO1 & HA1 & GO1 --> COSMOS_CUS[(Cosmos DB Stamp<br/>cosmos-orl-alwayson-centralus<br/>clustering only)]
        HA1 --> QS_CUS_HA[(Queue Storage<br/>sthaalwaysoncentra<br/>ChatMessages streams)]
        GO1 --> QS_CUS_GO[(Queue Storage<br/>sthaalwaysoncentra<br/>tenant-stream-0..3)]
    end

    subgraph SEC_APPS[Sweden Central Stamp]
        SEC --> HO2[HelloOrleons]
        SEC --> HA2[HelloAgents<br/>SSE live chat]
        SEC --> GO2[GraphOrleons<br/>SSE live graph]
        SEC --> DX2[DarkUxChallenge]
        HO2 & HA2 & GO2 --> COSMOS_SEC[(Cosmos DB Stamp<br/>cosmos-orl-alwayson-swedencentral<br/>clustering only)]
        HA2 --> QS_SEC_HA[(Queue Storage<br/>sthaalwaysonsweden<br/>ChatMessages streams)]
        GO2 --> QS_SEC_GO[(Queue Storage<br/>sthaalwaysonsweden<br/>tenant-stream-0..3)]
    end

    subgraph GLOBAL[🟣 Global / Replicated Resources]
        COSMOS_GLOBAL[(Cosmos DB Global<br/>cosmos-alwayson-a2nyh4<br/>grain state · multi-region)]
        EH[Event Hub<br/>eh-alwayson / graph-events]
        CAPTURE[Blob Storage<br/>stadlsehalwayson<br/>Avro capture]
        ACR[Container Registry<br/>acralwaysona2nyh4]
        AI[Application Insights<br/>ai-alwayson]
        EH --> CAPTURE
    end

    HO1 & HA1 & GO1 & HO2 & HA2 & GO2 --> COSMOS_GLOBAL
    GO1 & GO2 --> EH
    CUS_APPS & SEC_APPS -.->|pull images| ACR

    style GLOBAL fill:#4A1A6B,stroke:#2D0E42,color:#FFFFFF
    style COSMOS_GLOBAL fill:#4A1A6B,stroke:#7B3FA0,color:#FFFFFF
    style EH fill:#4A1A6B,stroke:#7B3FA0,color:#FFFFFF
    style CAPTURE fill:#4A1A6B,stroke:#7B3FA0,color:#FFFFFF
    style ACR fill:#4A1A6B,stroke:#7B3FA0,color:#FFFFFF
    style AI fill:#4A1A6B,stroke:#7B3FA0,color:#FFFFFF
```

---

## Application Architectures

### HelloAgents

> Source: [`src/HelloAgents/`](../src/HelloAgents/) · Live: [agents.alwayson.actor](https://agents.alwayson.actor)

```mermaid
graph LR
    subgraph K8s[AKS Namespace: helloagents]
        WEB[Web Pod ×2<br/>Next.js<br/>SSE live push] -->|API calls| SILO[Silo Pod ×2<br/>:8080 · :11111]
    end

    subgraph Grains
        SILO --> AG[AgentGrain<br/>persona · groups]
        SILO --> CG[ChatGroupGrain<br/>messages · agents]
        SILO --> LI[LlmIntentGrain<br/>fire-and-forget LLM]
        SILO --> AR[AgentRegistryGrain<br/>singleton]
        SILO --> GR[GroupRegistryGrain<br/>singleton]
    end

    LI -->|chat completions| OAI[Azure OpenAI<br/>ai-svc-alwayson]
    AG & CG & LI & AR & GR -->|grain state| GC[(🟣 Cosmos Global<br/>cosmos-alwayson-a2nyh4<br/>helloagents-storage)]
    SILO -->|clustering| SC[(Cosmos Stamp<br/>cosmos-orl-alwayson-region<br/>helloagents-cluster)]
    SILO -->|ChatMessages stream| QS[(Queue Storage<br/>sthaalwayson-region<br/>chatmessages-0..7)]

    style GC fill:#4A1A6B,stroke:#7B3FA0,color:#fff
    style OAI fill:#4A1A6B,stroke:#7B3FA0,color:#fff
```

| Component | Detail | Source |
|-----------|--------|--------|
| **Grains** | `AgentGrain` · `ChatGroupGrain` · `LlmIntentGrain` · `AgentRegistryGrain` · `GroupRegistryGrain` | [`Grains/`](../src/HelloAgents/HelloAgents.Api/Grains/) · [`Domain.cs`](../src/HelloAgents/HelloAgents.Api/Domain.cs) |
| **Grain State** | 🟣 Global Cosmos → `helloagents` / `helloagents-storage` | [`Config.cs:15`](../src/HelloAgents/HelloAgents.Api/Config.cs) |
| **Clustering** | Stamp Cosmos → `helloagents-cluster` | [`Config.cs:16`](../src/HelloAgents/HelloAgents.Api/Config.cs) |
| **Streaming** | `AzureQueueStreams("ChatMessages")` → Queue Storage | [`Program.cs:31`](../src/HelloAgents/HelloAgents.Api/Program.cs) |
| **AI** | 🟣 Azure OpenAI via `LlmIntentGrain` streaming | [`LlmIntentGrain.cs:237`](../src/HelloAgents/HelloAgents.Api/Grains/LlmIntentGrain.cs) |
| **SSE** | `/api/groups/{id}/stream` — `text/event-stream` live push | [`Endpoints.cs:212`](../src/HelloAgents/HelloAgents.Api/Endpoints.cs) |
| **Frontend** | Next.js SPA · port 4200 locally | [`HelloAgents.Web/`](../src/HelloAgents/HelloAgents.Web/) |
| **Pods** | 2× silo (`:8080` + `:11111`) + 2× web | [`clusters/base/apps/helloagents/`](../clusters/base/apps/helloagents/) |

### GraphOrleons

> Source: [`src/GraphOrleons/`](../src/GraphOrleons/) · Live: [events.alwayson.actor](https://events.alwayson.actor)

Grain keys for tenants without colons remain unchanged to preserve existing component state.
Tenants containing colons now use separate encoded keys. Previously, their events were
attributed to the prefix before the first colon, so existing mixed state cannot be
automatically assigned to the original tenants. Avoid running old and new API versions
concurrently when accepting events for such tenants.

```mermaid
graph LR
    subgraph K8s[AKS Namespace: graphorleons]
        WEB[Web Pod ×2<br/>Vite React<br/>SSE live push] -->|API calls| SILO[Silo Pod ×2<br/>:8080 · :11111]
    end

    subgraph Grains
        SILO --> TG[TenantGrain<br/>models · activeModelId]
        SILO --> CG[ComponentGrain<br/>properties · periodic flush]
        SILO --> MG[ModelGrain<br/>FSM graph state]
        SILO --> TR[TenantRegistryGrain<br/>singleton]
    end

    TG & CG & MG & TR -->|grain state| GC[(🟣 Cosmos Global<br/>cosmos-alwayson-a2nyh4<br/>graphorleons-grainstate)]
    MG -->|model docs| MC[(🟣 Cosmos Global<br/>graphorleons-models<br/>HPK: /tenantId<br/>/modelId)]
    SILO -->|clustering + pubsub| SC[(Cosmos Stamp<br/>cosmos-orl-alwayson-region<br/>cluster · pubsub)]
    SILO -->|ComponentUpdates stream| QS[(Queue Storage<br/>sthaalwayson-region<br/>tenant-stream-0..3)]
    SILO -->|event archival| EH[🟣 Event Hub<br/>eh-alwayson/graph-events<br/>4 partitions]
    EH -->|Avro capture| BL[🟣 Blob Storage<br/>stadlsehalwayson<br/>graph-events-archive]

    style GC fill:#4A1A6B,stroke:#7B3FA0,color:#fff
    style MC fill:#4A1A6B,stroke:#7B3FA0,color:#fff
    style EH fill:#4A1A6B,stroke:#7B3FA0,color:#fff
    style BL fill:#4A1A6B,stroke:#7B3FA0,color:#fff
```

| Component | Detail | Source |
|-----------|--------|--------|
| **Grains** | `TenantGrain` · `ComponentGrain` (periodic flush) · `ModelGrain` (FSM) · `TenantRegistryGrain` | [`GraphOrleons.Api/`](../src/GraphOrleons/GraphOrleons.Api/) |
| **Grain State** | 🟣 Global Cosmos → `graphorleons` / `graphorleons-grainstate` | [`ResourceNames.cs`](../src/GraphOrleons/GraphOrleons.AppHost/ResourceNames.cs) |
| **Models Store** | 🟣 Global Cosmos → `graphorleons-models` (hierarchical partition: `/tenantId`, `/modelId`) | [`AppHost.cs`](../src/GraphOrleons/GraphOrleons.AppHost/AppHost.cs) |
| **Clustering** | Stamp Cosmos → `graphorleons-cluster` + `graphorleons-pubsub` | [`ResourceNames.cs`](../src/GraphOrleons/GraphOrleons.AppHost/ResourceNames.cs) |
| **Streaming** | `AzureQueueStreams("ComponentUpdates")` → `tenant-stream-{0..3}` | [`Program.cs:49,62`](../src/GraphOrleons/GraphOrleons.Api/Program.cs) · [`Domain.cs:111`](../src/GraphOrleons/GraphOrleons.Api/Domain.cs) |
| **Event Archival** | 🟣 `EventHubEventArchive` → `eh-alwayson/graph-events` | [`EventHubEventArchive.cs`](../src/GraphOrleons/GraphOrleons.Api/EventHubEventArchive.cs) |
| **Capture** | 🟣 Avro → Blob `stadlsehalwayson/graph-events-archive` (UserAssigned MI) | `az eventhubs eventhub show --namespace-name eh-alwayson -g rg-alwayson-global -n graph-events --query captureDescription` |
| **SSE** | `/api/tenants/{tenantId}/stream` — `text/event-stream` live push | [`Endpoints.cs:110`](../src/GraphOrleons/GraphOrleons.Api/Endpoints.cs) |
| **FSM** | `ModelStateMachine.Apply()` — pure function state transitions | [`ModelStateMachine.cs`](../src/GraphOrleons/GraphOrleons.Api/ModelStateMachine.cs) |
| **Frontend** | Vite React SPA · port 4300 locally | [`GraphOrleons.Web/`](../src/GraphOrleons/GraphOrleons.Web/) |
| **Pods** | 2× silo + 2× web | [`clusters/base/apps/graphorleons/`](../clusters/base/apps/graphorleons/) |

---

## ADR Overview

> Full ADRs: [`docs/adr/`](adr/) (excerpt)

| # | Decision | Summary |
|---|----------|---------|
| [0001](adr/0001-deployment-strategy-DI.md) | Deployment Strategy — Flux | Per-cluster Flux for distributed resilient deployments |
| [0002](adr/0002-multi-stamp-architecture-DI.md) | Multi-Stamp Architecture | Active-active regional stamps for fault isolation |
| [0003](adr/0003-application-framework-DI.md) | Application Framework — Orleans | Virtual actor model for per-entity concurrency |
| [0005](adr/0005-architecture-pattern-DI.md) | Architecture Pattern — Event-Driven | Delayed/batched writes, Event Hub archival |
| [0006](adr/0006-database-choice-DI.md) | Database — Cosmos DB | Global distribution + Orleans persistence |
| [0007](adr/0007-messaging-platform-DI.md) | Messaging — Event Hubs | Event-driven with Cosmos streams |
| [0033](adr/0033-coding-principles-DI.md) | Coding Principles | Grokking Simplicity & A Philosophy of Software Design |
| [0034](adr/0034-module-design-DI.md) | Module Design | Full business functionality, no hosting concerns |
| [0041](adr/0041-global-application-frontdoor-ingress-DI.md) | Front Door Ingress | Multi-silo global ingress with session affinity |
| [0062](adr/0062-orleans-cosmos-gateway-mode-sigsegv-DI.md) | Cosmos Gateway Mode | Prevents RNTBD SIGSEGV on .NET 10 |

---

## Flux / GitOps Configuration

```mermaid
graph LR
    subgraph clusters/base
        INFRA[infra/] --> CM[cert-manager]
        INFRA --> DNS[external-dns]
        INFRA --> AMA[AMA metrics config]
        APPS[apps/] --> HO[helloorleons/]
        APPS --> HA[helloagents/]
        APPS --> GO[graphorleons/]
        APPS --> DX[darkux/]
        APPS --> OI[orleans-infra-component/]
    end

    subgraph Regional Overlays
        CUS[centralus/] -->|patches| APPS
        SEC[swedencentral/] -->|patches| APPS
    end
```

- **Base** ([`clusters/base/`](../clusters/base/)) — shared manifests for all regions
- **Regional overlays** ([`clusters/centralus/`](../clusters/centralus/), [`clusters/swedencentral/`](../clusters/swedencentral/)) — stamp-specific env vars
- **Image automation** — Flux scans ACR for `{timestamp}-{hash}` tags, auto-updates deployment images (e.g. [`helloagents/image-automation.yaml`](../clusters/base/apps/helloagents/image-automation.yaml))
- **Orleans infra** — shared headless service + RBAC ([`orleans-infra-component/`](../clusters/base/apps/orleans-infra-component/))

---

## Grafana Dashboards & Health Model

### Dashboards

- Per-app dashboards: `helloorleons`, `helloagents`, `graphorleons`, `darkux`
- Generated from [`scripts/grafana/`](../scripts/grafana/) with deployment-resolved inputs. Checked-in resource IDs are not generation defaults.
- Panels: Front Door metrics, Cosmos DB, pod restarts/OOM/CPU/memory, gateway latency
- HelloAgents AI row separates observed usage (`InputTokens`, `OutputTokens`, `ModelRequests`) from static allocation snapshots (`deploymentAllocations`, `quotaSnapshots`) with explicit `observedAtUtc` timestamp metadata from [`scripts/grafana/config.json`](../scripts/grafana/config.json)
- The full `azd up` lifecycle publishes only HelloAgents using the named deployment's tenant, subscription and `globalResourceGroupName`. The publisher validates the Azure account, successful `deploy-global`/`deploy-stamp-*` outputs and live resource IDs before generation. It does not switch the Azure account or azd environment. A publication failure fails the run. Application rollout and recovery both require the complete lifecycle, with all seven image builds and unchanged source attribution, not standalone hooks or partial application deployment.
- AI snapshot ownership remains independent: a snapshot must match the deployed AI account, subscription and resource group, or generation fails. Its allocation, quota and observation metadata are never relabeled onto a different account.
- Foundry retains `gpt-41-mini` as default and keeps the existing Luna deployment hidden. The failed latency gate is not waived by an infrastructure rollout.

### Health Model Signals (43 total) - [`scripts/healthmodel/signals.ts`](../scripts/healthmodel/signals.ts) -> generated modules in [`infra/healthmodel/`](../infra/healthmodel/)

- **Generated modules:** [`app.bicep`](../infra/healthmodel/app.bicep), [`platform.bicep`](../infra/healthmodel/platform.bicep), [`all-platforms.bicep`](../infra/healthmodel/all-platforms.bicep)
- **CloudHealth API contract in use:** `2026-11-01` stable across deployed included health models and CLI serialization paths
- **Layout ownership model:** `scripts/healthmodel/layout.ts` is the shared pure layout calculation; [`scripts/healthmodel/link-discovery-root.sh`](../scripts/healthmodel/link-discovery-root.sh) owns realized-graph post-provision responsibilities (discovery-root linking, scoped relationship cleanup, and full-model coordinate writes)
- **Portal viewport:** If a graph looks empty after relayout, select **Fit to view** in the Graph view.

| Category | Signals |
|----------|---------|
| **Pod** | Restarts, OOMKilled, CrashLoopBackOff, CPU pressure, CPU throttling, memory pressure, node conditions |
| **AKS** | Failed pods per cluster |
| **Front Door** | 5XX %, 4XX count, origin latency, total latency |
| **Cosmos DB** | Availability %, client errors, normalized RU %, throttled (429) |
| **AI Services** | Availability, first-response latency, 429 capacity pressure, content blocked |
| **Storage Queues** | Availability, E2E latency, transaction errors |
| **Blob Storage** | Availability, E2E latency, transaction errors |
| **Event Hubs** | Throttled, server errors, capture backlog, replication lag |

### Health Models on Azure

| Model | CLI Watch Command |
|-------|-------------------|
| `hm-alwayson` | `az health-models-tui --model-name hm-alwayson -g rg-alwayson-global` |
| `hm-helloagents` | `az health-models-tui --model-name hm-helloagents -g rg-alwayson-global` |
| `hm-helloorleons` | `az health-models-tui --model-name hm-helloorleons -g rg-alwayson-global` |
| `hm-graphorleons` | `az health-models-tui --model-name hm-graphorleons -g rg-alwayson-global` |
| `hm-darkux` | `az health-models-tui --model-name hm-darkux -g rg-alwayson-global` |

---

## Testing

| Type | Framework | Apps | How to Run | Source |
|------|-----------|------|------------|--------|
| **Unit / Integration** | TUnit + Aspire.Hosting.Testing | All 4 | `cd src/<App> && dotnet test` | e.g. [`HelloAgents.Tests/`](../src/HelloAgents/HelloAgents.Tests/) |
| **E2E (Browser)** | Playwright | All 4 | `cd src/<App>/<App>.E2E && npm ci && npx playwright test` | e.g. [`HelloAgents.E2E/`](../src/HelloAgents/HelloAgents.E2E/) |
| **Load** | Locust | All 4 | `cd src/<App>/<App>.LoadTest && locust -f locustfile.py` | e.g. [`HelloAgents.LoadTest/`](../src/HelloAgents/HelloAgents.LoadTest/) |
| **Accessibility** | axe-core/playwright | DarkUxChallenge | Integrated in E2E suite | [`DarkUxChallenge.E2E/`](../src/DarkUxChallenge/DarkUxChallenge.E2E/) |
| **Health Models TUI (local)** | pytest | health-models-tui | `cd src/health-models-tui && uv sync --locked --python 3.11 && uv run --locked python -m pytest azext_health_models_tui/tests/ -v` | [`health-models-tui/tests/`](../src/health-models-tui/azext_health_models_tui/tests/) |

Use the SDK pinned in root `global.json`; no Aspire workload is required. `src/src.slnx` now covers all 18 current .NET projects. Run Docker-backed app stacks sequentially because local ports overlap.

Browser runs require the actual Aspire-injected endpoint variables and an explicit local project: `chromium` for DarkUxChallenge, `local` for the other apps. Production aliases are not local test targets. The excluded Python E2E file mutates live Azure resources and is not part of local verification.

### CI Test Strategy

- DarkUx backend tests: up to **3 attempts**, with a nonzero result if all fail
- E2E: **2 retries** in CI, run via Aspire orchestrator
- Results: TRX reports published, Playwright HTML artifacts (5-day retention); Aspire-hosted E2E checks both the resource exit code and the test report

---

## CI/CD - [GitHub Actions](../.github/workflows/)

| Workflow | Trigger | What it Does |
|----------|---------|-------------|
| [`helloorleons-cicd.yml`](../.github/workflows/helloorleons-cicd.yml) | `src/HelloOrleons/**` push | Build → TUnit tests → Docker buildx bake → Push ACR → Verify Flux deploy |
| [`helloagents-cicd.yml`](../.github/workflows/helloagents-cicd.yml) | `src/HelloAgents/**` push | Build → TUnit + Playwright E2E → Docker → ACR → Verify deploy |
| [`graphorleons-cicd.yml`](../.github/workflows/graphorleons-cicd.yml) | `src/GraphOrleons/**` push | Build → TUnit + Playwright E2E → Docker → ACR → Verify deploy |
| [`darkux-cicd.yml`](../.github/workflows/darkux-cicd.yml) | `src/DarkUxChallenge/**` push | Build → TUnit + Playwright E2E → Docker → ACR → Verify deploy |
| [`azure-dev.yml`](../.github/workflows/azure-dev.yml) | `infra/**` push / daily schedule | Bicep deploy (provision + configure) |
| [`app-build-push.yml`](../.github/workflows/app-build-push.yml) | Reusable | Multi-arch container build, ACR push, K8s manifest update |
| [`app-e2e-aspire.yml`](../.github/workflows/app-e2e-aspire.yml) | Reusable | Playwright E2E via Aspire CLI orchestrator |
| [`app-verify-deploy.yml`](../.github/workflows/app-verify-deploy.yml) | Reusable | Verify Flux rollout + production smoke tests |

---

## AlwaysOn.Orleans Library

> [`src/AlwaysOn.Orleans/`](../src/AlwaysOn.Orleans/)

### What it Solves

- **Aspire JSON camelCase conflicts** — Aspire DI uses camelCase, Orleans expects PascalCase ([ADR-0059](adr/0059-orleans-cosmos-aspire-known-issues-DI.md))
- **Explicit provider config** — no Aspire auto-config (causes "Could not find Clustering" errors) ([ADR-0058](adr/0058-orleans-explicit-provider-config-DI.md))
- **Gateway mode for .NET 10** — prevents RNTBD SIGSEGV crashes ([ADR-0062](adr/0062-orleans-cosmos-gateway-mode-sigsegv-DI.md) · [`CosmosClientFactory.cs:20`](../src/AlwaysOn.Orleans/CosmosClientFactory.cs))
- **Dual Cosmos endpoints** — separates regional clustering from global grain state ([`OrleansHostingExtensions.cs:48-49`](../src/AlwaysOn.Orleans/OrleansHostingExtensions.cs))
- **K8s + Emulator support** — conditional resource creation, dev certificate handling ([`OrleansHostingExtensions.cs:55`](../src/AlwaysOn.Orleans/OrleansHostingExtensions.cs))

### Usage ([`OrleansHostingExtensions.cs:18`](../src/AlwaysOn.Orleans/OrleansHostingExtensions.cs))

```csharp
builder.AddAlwaysOnOrleans(silo =>
{
    silo.AddAzureQueueStreams("ChatMessages", ...);
    silo.AddDashboard();
});
```

### Configuration ([`OrleansCosmosOptions.cs`](../src/AlwaysOn.Orleans/OrleansCosmosOptions.cs) · env vars)

```bash
# Grain state (global, multi-region replicated)
AlwaysOn__GrainStorage__Endpoint=AccountEndpoint=https://cosmos-alwayson-a2nyh4.documents.azure.com:443/
AlwaysOn__GrainStorage__Database=helloagents
AlwaysOn__GrainStorage__Container=helloagents-storage

# Clustering (per-stamp, no replication)
AlwaysOn__Clustering__Endpoint=AccountEndpoint=https://cosmos-orl-alwayson-centralus.documents.azure.com:443/
AlwaysOn__Clustering__Container=helloagents-cluster

# Optional: PubSub (for streaming apps)
AlwaysOn__PubSub__Container=graphorleons-pubsub
```

### Key Design Decisions

- **Gateway mode always** — [`CosmosClientFactory.cs:20`](../src/AlwaysOn.Orleans/CosmosClientFactory.cs): `ConnectionMode.Gateway`
- **K8s auto-detection** — [`OrleansHostingExtensions.cs:55`](../src/AlwaysOn.Orleans/OrleansHostingExtensions.cs): checks `KUBERNETES_SERVICE_HOST`
- **DefaultAzureCredential** — [`CosmosClientFactory.cs:36`](../src/AlwaysOn.Orleans/CosmosClientFactory.cs): Managed Identity in K8s, CLI/emulator locally
- **Strict validation** — [`OrleansHostingExtensions.cs:42`](../src/AlwaysOn.Orleans/OrleansHostingExtensions.cs): `ArgumentException.ThrowIfNullOrEmpty` if clustering endpoint missing

---

## CLI Examples & Verification

### Local Development (Aspire)

```bash
# Start HelloAgents locally
cd src/HelloAgents
dotnet run --project HelloAgents.AppHost

# Start GraphOrleons locally
cd src/GraphOrleons
dotnet run --project GraphOrleons.AppHost

# Run unit tests
cd src/HelloAgents
dotnet test HelloAgents.Tests

# Run E2E tests
cd src/HelloAgents/HelloAgents.E2E
npm ci && npx playwright install --with-deps chromium
npm test

# Run load tests
cd src/HelloAgents/HelloAgents.LoadTest
locust -f locustfile.py --host=https://agents.alwayson.actor
```

### Kubernetes / AKS

```bash
# Get credentials
az aks get-credentials -g rg-alwayson-centralus-001 -n aks-alwayson-centralus-001

# Check silo pod health
kubectl -n helloagents get pods -o wide
kubectl -n graphorleons get pods -o wide
kubectl -n helloorleons get pods -o wide

# Check silo logs for errors
kubectl -n helloagents logs deployment/helloagents --tail=50 | grep -iE "error|fail|warn"

# Force-restart frozen pods (Flux-safe - no annotation changes)
kubectl -n helloagents delete pods --all

# Check Orleans membership table refresh
kubectl -n helloagents logs deployment/helloagents --tail=100 | grep -i membership
```

### Azure Monitor & Metrics

```bash
# Cosmos DB RU consumption (last 6h)
az monitor metrics list \
  --resource "/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-global/providers/Microsoft.DocumentDB/databaseAccounts/cosmos-alwayson-a2nyh4" \
  --metric "NormalizedRUConsumption" --interval PT1H \
  --query "value[0].timeseries[0].data[-6:].{time:timeStamp, max:maximum}" -o table

# Event Hub incoming messages (last 24h)
az monitor metrics list \
  --resource "/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-global/providers/Microsoft.EventHub/namespaces/eh-alwayson" \
  --metric "IncomingMessages" --interval PT6H \
  --query "value[0].timeseries[0].data[].{time:timeStamp, total:total}" -o table

# Front Door request count
az monitor metrics list \
  --resource "/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-global/providers/Microsoft.Cdn/profiles/fd-alwayson" \
  --metric "RequestCount" --interval PT1H \
  --query "value[0].timeseries[0].data[-6:].{time:timeStamp, total:total}" -o table
```

### Grafana Dashboard Generator

```bash
cd scripts/grafana
npm run build
npx ts-node deployment.ts "$AZURE_ENV_NAME" "$AZURE_SUBSCRIPTION_ID" \
  "$globalResourceGroupName" ../../.artifacts/grafana-deploy/targets.json
npm run generate -- ../../.artifacts/grafana-deploy/targets.json helloagents
# Output: docs/grafana/*.json
```

Create `.artifacts/grafana-deploy` first. `deployment.ts` reads the explicitly named azd environment and checks its tenant/subscription against Azure. Every global and stamp resource comes from deployment outputs and is checked with an exact resource GET, including Front Door profiles that generic resource inventory can omit. Missing, failed or mismatched outputs stop generation. `generate.ts` requires the resolved config file; it has no historical-target fallback. The optional selector defaults to `all`; a single app regenerates only that app.

Dashboard-only publication uses `scripts/grafana/deploy.sh` with the deployment resource group, location, subscription, environment and optional app selector. Single AI app publication also checks its reviewed AI destination. Mixed-target bulk publication requires explicit destination arguments. Publication updates resources in place, without deleting dashboards first. Other app definitions are not touched by a single-app publication.

### Health Model Generator

```bash
cd scripts/healthmodel
npm install
npx ts-node generate.ts
# Output: infra/healthmodel/healthmodel.bicep
```

---

## Azure Portal Links

| Resource | Portal Link |
|----------|-------------|
| **Subscription** | [ME-MngEnvMCAP462928-anbossar-1](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/overview) |
| **Application Insights** | [ai-alwayson](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-global/providers/Microsoft.Insights/components/ai-alwayson/overview) |
| **Front Door** | [fd-alwayson](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-global/providers/Microsoft.Cdn/profiles/fd-alwayson/overview) |
| **Event Hub** | [eh-alwayson](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-global/providers/Microsoft.EventHub/namespaces/eh-alwayson/overview) |
| **Cosmos DB (Global)** | [cosmos-alwayson-a2nyh4](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-global/providers/Microsoft.DocumentDB/databaseAccounts/cosmos-alwayson-a2nyh4/overview) |
| **Cosmos DB (CentralUS)** | [cosmos-orl-alwayson-centralus](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-centralus-001/providers/Microsoft.DocumentDB/databaseAccounts/cosmos-orl-alwayson-centralus/overview) |
| **Cosmos DB (Sweden)** | [cosmos-orl-alwayson-swedencentral](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-swedencentral-001/providers/Microsoft.DocumentDB/databaseAccounts/cosmos-orl-alwayson-swedencentral/overview) |
| **AKS (CentralUS)** | [aks-alwayson-centralus-001](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-centralus-001/providers/Microsoft.ContainerService/managedClusters/aks-alwayson-centralus-001/overview) |
| **AKS (Sweden)** | [aks-alwayson-swedencentral-001](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-swedencentral-001/providers/Microsoft.ContainerService/managedClusters/aks-alwayson-swedencentral-001/overview) |
| **Monitor (CentralUS)** | [amw-alwayson-centralus](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-centralus/providers/Microsoft.Monitor/accounts/amw-alwayson-centralus/overview) |
| **Monitor (Sweden)** | [amw-alwayson-swedencentral](https://portal.azure.com/#@/resource/subscriptions/b2af20ad-98fa-4aa7-94c3-059663641d9f/resourceGroups/rg-alwayson-swedencentral/providers/Microsoft.Monitor/accounts/amw-alwayson-swedencentral/overview) |

---

## Health Model - Live Viewer

> Requires a local wheel install in an isolated extension directory (see `src/health-models-tui/README.md` install steps).

```bash
# Default: read-only model browser in the active subscription
az health-models-tui

# Optional resource-group filtered browser
az health-models-tui -g rg-alwayson-global

# Watch live health directly (interactive terminal dashboard)
az health-models-tui --model hm-alwayson -g rg-alwayson-global

# Watch specific app
az health-models-tui --model hm-helloagents -g rg-alwayson-global
az health-models-tui --model hm-graphorleons -g rg-alwayson-global

# Plain text mode (for CI/scripts) with explicit model
az health-models-tui --model hm-alwayson -g rg-alwayson-global --plain

# Non-TTY/no-model plain mode prints a finite model list
az health-models-tui --plain
```

---

## Lessons Learned

> See [LESSONS.md](../LESSONS.md) for the full list of lessons extracted from production incidents and git history.
