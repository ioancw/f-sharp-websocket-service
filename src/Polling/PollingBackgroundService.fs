namespace PollingService.Polling

open System
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open PollingService.Domain
open PollingService.Hubs

/// Hosted background service that:
///   1. Runs each IToolPoller on its own timer
///   2. Emits heartbeats on a separate timer
///   3. Pushes all events through the SignalR Hub
///
/// This is registered as a singleton hosted service in Program.fs.
type PollingBackgroundService
    (
        pollers: IToolPoller seq,
        hubContext: IHubContext<EventHub>,
        logger: ILogger<PollingBackgroundService>
    ) =
    inherit BackgroundService()

    let heartbeatInterval = TimeSpan.FromSeconds(30.0)

    /// Send an event to both the specific channel group AND the "all" group
    let broadcastEvent (event: PollingEvent) =
        task {
            let dto = PollingEvent.toDto event
            let channel = PollingEvent.channel event

            // Send to subscribers of the specific channel
            do! hubContext.Clients.Group(channel).SendAsync("ReceiveEvent", dto)

            // Also send to the "all" group
            do! hubContext.Clients.Group("all").SendAsync("ReceiveEvent", dto)

            logger.LogDebug("Broadcast {EventType} to channel {Channel}", dto.EventType, channel)
        }

    /// Run a single poller on a loop
    let runPoller (poller: IToolPoller) (interval: TimeSpan) (ct: CancellationToken) =
        task {
            logger.LogInformation("Starting poller for {Tool} with interval {Interval}s",
                poller.ToolSource, interval.TotalSeconds)

            while not ct.IsCancellationRequested do
                try
                    let! events = poller.Poll()

                    for event in events do
                        do! broadcastEvent event
                with ex ->
                    logger.LogError(ex, "Unhandled error in poller for {Tool}", poller.ToolSource)

                do! Task.Delay(interval, ct)
        }

    /// Heartbeat loop so clients know the service is alive
    let runHeartbeat (ct: CancellationToken) =
        task {
            while not ct.IsCancellationRequested do
                do! broadcastEvent (Heartbeat DateTimeOffset.UtcNow)
                do! Task.Delay(heartbeatInterval, ct)
        }

    override _.ExecuteAsync(ct: CancellationToken) =
        task {
            logger.LogInformation("PollingBackgroundService starting with {Count} pollers",
                pollers |> Seq.length)

            // Launch all pollers + heartbeat concurrently
            let pollerTasks =
                pollers
                |> Seq.map (fun p -> runPoller p (TimeSpan.FromSeconds(5.0)) ct)
                |> Seq.toArray

            let heartbeatTask = runHeartbeat ct

            let allTasks = Array.append pollerTasks [| heartbeatTask |]

            try
                do! Task.WhenAll(allTasks)
            with
            | :? OperationCanceledException ->
                logger.LogInformation("PollingBackgroundService shutting down gracefully")
            | ex ->
                logger.LogError(ex, "PollingBackgroundService encountered a fatal error")
        }
