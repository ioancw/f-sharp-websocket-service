namespace PollingService.Polling

open System
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open PollingService.Config
open PollingService.Domain
open PollingService.Hubs

/// Hosted background service that:
///   1. Runs each IToolPoller on its own configured interval
///   2. Emits heartbeats on a configurable timer
///   3. Pushes all events through the SignalR Hub
///   4. Applies exponential backoff on consecutive poller failures
///
/// This is registered as a singleton hosted service in Program.fs.
type PollingBackgroundService
    (
        pollers: IToolPoller seq,
        hubContext: IHubContext<EventHub>,
        config: PollingConfig,
        logger: ILogger<PollingBackgroundService>
    ) =
    inherit BackgroundService()

    let maxBackoff = TimeSpan.FromSeconds(60.0)

    let heartbeatInterval =
        TimeSpan.FromSeconds(float config.HeartbeatIntervalSeconds)

    /// Send an event to both the specific channel group AND the "all" group,
    /// excluding connections already in the channel group from the "all" broadcast
    /// to prevent duplicate delivery.
    let broadcastEvent (event: PollingEvent) =
        task {
            let dto = PollingEvent.toDto event
            let channel = PollingEvent.channel event

            // Send to subscribers of the specific channel
            do! hubContext.Clients.Group(channel).SendAsync("ReceiveEvent", dto)

            // Send to the "all" group, excluding connections that are already
            // subscribed to this specific channel to avoid duplicates
            let channelMembers = SubscriptionTracker.getChannelMembers channel
            do! hubContext.Clients.GroupExcept("all", channelMembers).SendAsync("ReceiveEvent", dto)

            logger.LogDebug("Broadcast {EventType} to channel {Channel}", dto.EventType, channel)
        }

    /// Run a single poller on a loop with exponential backoff on failures
    let runPoller (poller: IToolPoller) (ct: CancellationToken) =
        task {
            let interval = poller.Interval

            logger.LogInformation("Starting poller for {Tool} with interval {Interval}s",
                poller.ToolSource, interval.TotalSeconds)

            let mutable consecutiveFailures = 0

            while not ct.IsCancellationRequested do
                try
                    let! events = poller.Poll()

                    for event in events do
                        do! broadcastEvent event

                    consecutiveFailures <- 0
                    do! Task.Delay(interval, ct)
                with
                | :? OperationCanceledException -> ()
                | ex ->
                    consecutiveFailures <- consecutiveFailures + 1

                    logger.LogError(ex, "Unhandled error in poller for {Tool} (failure #{Count})",
                        poller.ToolSource, consecutiveFailures)

                    // Exponential backoff: interval * 2^failures, capped at maxBackoff
                    let backoff =
                        let factor = Math.Pow(2.0, float consecutiveFailures)
                        let delayed = TimeSpan.FromTicks(int64 (float interval.Ticks * factor))
                        if delayed > maxBackoff then maxBackoff else delayed

                    logger.LogWarning("Backing off poller {Tool} for {Backoff}s",
                        poller.ToolSource, backoff.TotalSeconds)

                    do! Task.Delay(backoff, ct)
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
                |> Seq.map (fun p -> runPoller p ct :> Task)
                |> Seq.toArray

            let heartbeatTask = runHeartbeat ct :> Task

            let allTasks = Array.append pollerTasks [| heartbeatTask |]

            try
                do! Task.WhenAll(allTasks)
            with
            | :? OperationCanceledException ->
                logger.LogInformation("PollingBackgroundService shutting down gracefully")
            | ex ->
                logger.LogError(ex, "PollingBackgroundService encountered a fatal error")
        }
