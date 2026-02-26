# F# Polling to WebSocket Microservice

A lightweight F# microservice that polls internal tools on configurable intervals
and broadcasts events to connected clients over WebSocket using SignalR.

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

Each **poller** implements `IToolPoller` and runs on its own interval. The
`PollingBackgroundService` orchestrates them all, converts their output into
`PollingEvent` discriminated union values, and pushes them through a SignalR Hub.

Clients connect to the `/events` WebSocket endpoint and subscribe to channels
(e.g. `data:MarketData`, `alert:Critical`) or to everything via `SubscribeAll`.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (or later)
- Docker (optional, for containerised deployment)

## How to Build

```bash
cd src
dotnet build
```

## How to Run

```bash
cd src
dotnet run
```

The service starts on `http://localhost:5000` by default. You should see output
like:

```
info: PollingService.Polling.PollingBackgroundService
      PollingBackgroundService starting with 1 pollers
info: PollingService.Polling.PollingBackgroundService
      Starting poller for MarketData with interval 5s
```

### Available Endpoints

| Endpoint      | Protocol | Description                                   |
|---------------|----------|-----------------------------------------------|
| `GET /`       | HTTP     | Smoke test — returns a plain text confirmation |
| `GET /health` | HTTP     | Health check (returns 200 when healthy)        |
| `WS /events`  | WebSocket| SignalR hub — connect here to receive events   |

### Overriding the URL

```bash
dotnet run --urls "http://localhost:8080"
```

Or set the `ASPNETCORE_URLS` environment variable.

## Docker

```bash
cd src
docker build -t polling-service .
docker run -p 8080:8080 polling-service
```

The container exposes port 8080 and the service listens on `http://+:8080`.

## Configuration

All configuration lives in `src/appsettings.json`. You can override any value
via environment variables using the standard ASP.NET Core `__` separator
(e.g. `Polling__HeartbeatIntervalSeconds=10`).

### Polling section

```json
{
  "Polling": {
    "HeartbeatIntervalSeconds": 30,
    "Targets": [
      {
        "Name": "MarketData",
        "Url": "http://internal-tool-1/api/latest",
        "IntervalSeconds": 5,
        "Enabled": true
      }
    ]
  }
}
```

| Field                      | Description                                      |
|----------------------------|--------------------------------------------------|
| `HeartbeatIntervalSeconds` | How often (in seconds) to send heartbeat events   |
| `Targets[].Name`           | Logical name — maps to a `ToolSource` DU case     |
| `Targets[].Url`            | The HTTP endpoint to poll                         |
| `Targets[].IntervalSeconds`| Polling frequency in seconds                      |
| `Targets[].Enabled`        | Set to `false` to skip this target                |

### CORS section

```json
{
  "Cors": {
    "AllowedOrigins": ["*"]
  }
}
```

Set `AllowedOrigins` to `["*"]` to allow any origin (development), or to a list
of specific origins for production (e.g. `["https://dashboard.example.com"]`).

### Logging section

Uses standard ASP.NET Core logging configuration. Set `PollingService` to
`Debug` to see per-event broadcast logs.

## Adding a New Poller

1. Create a type implementing `IToolPoller` in `Polling/InternalToolPoller.fs`:

   ```fsharp
   type MyPoller() =
       interface IToolPoller with
           member _.ToolSource = ToolSource.Custom "MyTool"
           member _.Interval = TimeSpan.FromSeconds(10.0)
           member _.Poll() =
               task {
                   // call your internal tool here
                   return [ DataUpdate {| ... |} ]
               }
   ```

2. Register it in `Program.fs`:

   ```fsharp
   builder.Services.AddSingleton<IToolPoller, MyPoller>() |> ignore
   ```

3. That's it — the `PollingBackgroundService` picks up all registered
   `IToolPoller` implementations automatically.

### Error handling

If a poller throws, the service catches the exception, logs it, and applies
exponential backoff (doubling the delay on each consecutive failure, up to 60
seconds). The poller resets to its normal interval on the next success.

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

## Project Structure

```
src/
├── Domain/
│   └── Messages.fs          # Core types: PollingEvent DU, DTOs
├── Config/
│   └── Settings.fs           # Configuration records (PollingConfig, CorsConfig)
├── Hubs/
│   └── EventHub.fs           # SignalR Hub + subscription tracker
├── Polling/
│   ├── InternalToolPoller.fs  # IToolPoller interface + implementations
│   └── PollingBackgroundService.fs  # Orchestrator with backoff
├── Program.fs                 # Entry point, DI wiring, config binding
├── appsettings.json
├── Dockerfile
└── PollingService.fsproj
```

## Event Types

The service emits four event types, modelled as an F# discriminated union:

| Event               | Channel pattern      | Description                        |
|---------------------|----------------------|------------------------------------|
| `DataUpdate`        | `data:<Source>`      | New data from a polled tool        |
| `Alert`             | `alert:<Severity>`   | Warning or error from a tool       |
| `ToolStatusChange`  | `status:<Source>`    | A tool went up or down             |
| `Heartbeat`         | `heartbeat`          | Periodic liveness signal           |
