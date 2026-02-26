# F# Polling → WebSocket Microservice

A lightweight F# microservice that polls internal tools on configurable intervals
and broadcasts events to subscribers over WebSocket (via SignalR).

## Architecture

```
┌──────────────────────────────────────────────────────┐
│  PollingBackgroundService (Hosted Service)            │
│                                                       │
│  ┌─────────────┐  ┌─────────────┐  ┌──────────────┐ │
│  │ MarketData   │  │ RiskEngine  │  │ TradeBlotter │ │
│  │ Poller       │  │ Poller      │  │ Poller       │ │
│  └──────┬───────┘  └──────┬──────┘  └──────┬───────┘ │
│         │                 │                 │         │
│         └────────┬────────┴────────┬────────┘         │
│                  ▼                                    │
│           PollingEvent (DU)                           │
│           → DataUpdate | Alert | ToolStatusChange     │
│                  │                                    │
│                  ▼                                    │
│           SignalR Hub (/events)                       │
└──────────────────┬───────────────────────────────────┘
                   │ WebSocket
        ┌──────────┼──────────┐
        ▼          ▼          ▼
   Svelte App   Python     .NET
   Dashboard    Listener   Service
```

## Quick Start

```bash
cd src
dotnet run
```

The service starts on `http://localhost:5000`. The demo poller emits fake
GBP 10Y rate updates every 5 seconds.

- `GET /` — smoke test
- `GET /health` — health check
- `WS /events` — SignalR hub

## Connecting a Client

### JavaScript / TypeScript

```javascript
import * as signalR from "@microsoft/signalr";

const connection = new signalR.HubConnectionBuilder()
    .withUrl("http://localhost:5000/events")
    .withAutomaticReconnect()
    .build();

connection.on("ReceiveEvent", (event) => {
    console.log(`[${event.EventType}] ${event.Channel}: ${event.Payload}`);
});

await connection.start();

// Subscribe to specific channels
await connection.invoke("Subscribe", "data:MarketData");

// Or subscribe to everything
await connection.invoke("SubscribeAll");
```

### Python

```bash
pip install signalrcore
```

```python
from signalrcore.hub_connection_builder import HubConnectionBuilder

hub = HubConnectionBuilder() \
    .with_url("http://localhost:5000/events") \
    .build()

hub.on("ReceiveEvent", lambda args: print(f"Event: {args[0]}"))
hub.start()
hub.send("SubscribeAll", [])
```

## Adding a New Poller

1. Create a type implementing `IToolPoller` in `Polling/InternalToolPoller.fs`
2. Register it in `Program.fs`:
   ```fsharp
   builder.Services.AddSingleton<IToolPoller, MyNewPoller>() |> ignore
   ```
3. That's it — the `PollingBackgroundService` picks up all registered pollers automatically.

## Configuration

Edit `appsettings.json` to configure polling targets, intervals, and logging levels.

## Docker

```bash
cd src
docker build -t polling-service .
docker run -p 8080:8080 polling-service
```

## Project Structure

```
src/
├── Domain/
│   └── Messages.fs          # Core types: PollingEvent DU, DTOs
├── Config/
│   └── Settings.fs           # Configuration records
├── Hubs/
│   └── EventHub.fs           # SignalR Hub (subscribe/unsubscribe)
├── Polling/
│   ├── InternalToolPoller.fs  # IToolPoller interface + implementations
│   └── PollingBackgroundService.fs  # Orchestrator background service
├── Program.fs                 # Entry point, DI wiring
├── appsettings.json
├── Dockerfile
└── PollingService.fsproj
```
