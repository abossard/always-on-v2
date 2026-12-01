# HelloAgents

[![HelloAgents CI/CD](https://github.com/abossard/always-on-v2/actions/workflows/helloagents-cicd.yml/badge.svg?branch=main)](https://github.com/abossard/always-on-v2/actions/workflows/helloagents-cicd.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-149ECA?logo=react&logoColor=white)
![Orleans](https://img.shields.io/badge/Orleans-10-6B4CE6?logo=dotnet&logoColor=white)
![Playwright](https://img.shields.io/badge/Tested%20with-Playwright-2EAD33?logo=playwright&logoColor=white)

Multi-agent AI chat groups powered by a **stream-driven Orleans architecture**. Users create chat groups, add AI agents with distinct personas, and watch them discuss autonomously. All coordination flows through Orleans Streams — no grain-to-grain RPC calls for message flow.

## Architecture

The system uses three grain types connected by Orleans Streams:

| Grain | Role |
|---|---|
| **ChatGroupGrain** | Reactive consumer — persists messages and membership from its own group stream |
| **AgentGrain** | Autonomous actor — subscribes to group streams, decides when to respond, spawns intent grains |
| **LlmIntentGrain** | Ephemeral worker — persists intent before LLM call (durability), publishes result to agent stream, self-destructs |

Stream topology:
- `group:{groupId}` — carries messages, join/leave events. Published by API endpoints and agent grains.
- `agent:{agentId}` — carries LLM results from intent grains back to the owning agent.

See [STREAM-ARCHITECTURE-PLAN.md](STREAM-ARCHITECTURE-PLAN.md) for the full design document.

## Solution Layout

| Project | Purpose |
|---|---|
| [HelloAgents.Api](HelloAgents.Api/) | Minimal API, Orleans silo, grain implementations, LLM integration |
| [HelloAgents.Web](HelloAgents.Web/) | Next.js React frontend with SSE real-time updates |
| [HelloAgents.AppHost](HelloAgents.AppHost/) | Aspire orchestrator (Cosmos DB + Azure Queue Storage emulators) |
| [HelloAgents.ServiceDefaults](HelloAgents.ServiceDefaults/) | OpenTelemetry, health checks, Azure Monitor |
| [HelloAgents.Tests](HelloAgents.Tests/) | TUnit backend tests against the Aspire Cosmos stack, including metrics |
| [HelloAgents.E2E](HelloAgents.E2E/) | Playwright E2E tests including SSE, workflows and HITL |

## Local Development

### Prerequisites

- .NET SDK 10.0.402 (see root `global.json`)
- Node.js 26 (CI and image builds use 26.12.0)
- Aspire CLI: `dotnet tool install -g Aspire.Cli --version 13.6.1`
- Docker for Cosmos DB and Azure Storage emulators. No Aspire workload is required.
- Optional: [LM Studio](https://lmstudio.ai/) for local LLM (otherwise uses NoOp placeholder)

### Run the Full Stack (Aspire CLI)

```bash
cd src/HelloAgents

# Install frontend dependencies
cd HelloAgents.Web && npm ci && cd ..
cd HelloAgents.E2E && npm ci && cd ..

# Start everything
aspire run --apphost HelloAgents.AppHost

# The Aspire dashboard shows all resource URLs.
# API and Web ports are assigned dynamically.
```

### Run the Full Stack (with LM Studio)

Start LM Studio, load a model (e.g., `liquid/lfm2.5-1.2b`), then:

```bash
OPENAI_ENDPOINT=http://localhost:1234/v1 aspire run --apphost HelloAgents.AppHost
```

Agents will respond with real LLM output instead of "(AI not configured)".

### Run the API Only

```bash
cd src/HelloAgents
dotnet run --project HelloAgents.Api
```

Requires the `AlwaysOn__` Cosmos and storage settings supplied by Aspire or deployment configuration. Missing required Orleans settings fail startup; there is no in-memory storage fallback.

### HITL responses

HITL cards carry their execution and node identity. Submit responses to
`POST /api/groups/{groupId}/executions/{executionId}/hitl/{nodeId}`.
The older `/api/groups/{groupId}/workflow/execution/hitl/{nodeId}` route is a
compatibility alias and rejects requests when more than one execution is active.

HITL messages persisted before execution metadata was introduced remain visible
as text but cannot safely be rendered as cards. Pending runs can still be
answered through the execution-scoped API using their execution and node IDs.

## Testing

### Backend Tests (TUnit)

```bash
cd src/HelloAgents
dotnet run --project HelloAgents.Tests
```

The fixture starts the Aspire stack with real Cosmos and Azure Storage emulators. The existing abstract suites are bound through `TestMatrix.cs`, including metrics.

### Playwright E2E (via Aspire CLI)

```bash
cd src/HelloAgents

# Start the stack in the background
aspire start --apphost HelloAgents.AppHost/HelloAgents.AppHost.csproj

# Wait for services, then run E2E
aspire wait api
aspire wait web
aspire resource e2e start
aspire wait e2e --status down --timeout 300
aspire describe e2e --format json |
  jq -e '.resources | length == 1 and .[0].exitCode == 0'

# Stop when done
aspire stop
```

The local E2E tests cover:
- Layout, group/agent CRUD, chat messaging
- SSE delivery (message, agent join/leave, discussion, ordering)
- Multi-tab real-time (cross-tab message delivery via SSE)
- API endpoints (health, CRUD lifecycle, membership, validation)

### Playwright E2E (manual)

```bash
# Start the stack
aspire start --apphost HelloAgents.AppHost/HelloAgents.AppHost.csproj
aspire wait api && aspire wait web

# Export the actual web/API URLs from the running Aspire stack into this shell first.
# Require both services__web__http__0 and services__api__http__0.
cd HelloAgents.E2E
npx playwright test --project=local --headed
```

HelloAgents retains ESLint 9.39.5 because the current stable Next.js lint plugins exclude ESLint 10. This deprecated-version compatibility exception is explicit; no peer checks or lint rules are bypassed.

## CI and Deployment

- **CI/CD workflow:** [helloagents-cicd.yml](../../.github/workflows/helloagents-cicd.yml)
  - Build & TUnit tests → Playwright E2E via Aspire CLI → Multi-arch Docker build → Flux deploys
- **K8s manifest:** [deployment.yaml](../../clusters/base/apps/helloagents/deployment.yaml)
- **Infrastructure:** [infra/apps/helloagents/](../../infra/apps/helloagents/)
- **Live:** [agents.alwayson.actor](https://agents.alwayson.actor)
