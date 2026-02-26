namespace PollingService.Hubs

open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Logging
open System.Collections.Concurrent
open System.Collections.Generic
open System.Threading.Tasks

/// Tracks which connections are subscribed to which channels,
/// so the broadcast logic can avoid sending duplicates.
module SubscriptionTracker =

    /// channel -> set of connection IDs
    let private channelMembers =
        ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>()

    /// connection ID -> set of channels (for cleanup on disconnect)
    let private connectionChannels =
        ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>()

    let addSubscription (connectionId: string) (channel: string) =
        channelMembers
            .GetOrAdd(channel, fun _ -> ConcurrentDictionary<string, byte>())
            .TryAdd(connectionId, 0uy) |> ignore

        connectionChannels
            .GetOrAdd(connectionId, fun _ -> ConcurrentDictionary<string, byte>())
            .TryAdd(channel, 0uy) |> ignore

    let removeSubscription (connectionId: string) (channel: string) =
        match channelMembers.TryGetValue(channel) with
        | true, members -> members.TryRemove(connectionId) |> ignore
        | _ -> ()

        match connectionChannels.TryGetValue(connectionId) with
        | true, channels -> channels.TryRemove(channel) |> ignore
        | _ -> ()

    let removeConnection (connectionId: string) =
        match connectionChannels.TryRemove(connectionId) with
        | true, channels ->
            for kv in channels do
                match channelMembers.TryGetValue(kv.Key) with
                | true, members -> members.TryRemove(connectionId) |> ignore
                | _ -> ()
        | _ -> ()

    /// Get connection IDs subscribed to a specific channel (for dedup exclusion)
    let getChannelMembers (channel: string) : IReadOnlyList<string> =
        match channelMembers.TryGetValue(channel) with
        | true, members -> members.Keys |> Seq.toArray :> IReadOnlyList<string>
        | _ -> [||] :> IReadOnlyList<string>

/// SignalR Hub that clients connect to for receiving events.
///
/// Clients can:
///   - Subscribe to specific channels (e.g., "data:MarketData", "alert:Critical")
///   - Unsubscribe from channels
///   - SubscribeAll to receive every event
///   - Receive events via the "ReceiveEvent" method
type EventHub(logger: ILogger<EventHub>) =
    inherit Hub()

    /// Subscribe the calling client to a named channel.
    /// Uses SignalR Groups under the hood for efficient fan-out.
    member this.Subscribe(channel: string) : Task =
        task {
            logger.LogInformation("Client {ConnectionId} subscribing to {Channel}",
                this.Context.ConnectionId, channel)
            do! this.Groups.AddToGroupAsync(this.Context.ConnectionId, channel)
            SubscriptionTracker.addSubscription this.Context.ConnectionId channel
        }

    /// Unsubscribe from a channel
    member this.Unsubscribe(channel: string) : Task =
        task {
            logger.LogInformation("Client {ConnectionId} unsubscribing from {Channel}",
                this.Context.ConnectionId, channel)
            do! this.Groups.RemoveFromGroupAsync(this.Context.ConnectionId, channel)
            SubscriptionTracker.removeSubscription this.Context.ConnectionId channel
        }

    /// Subscribe to all events (joins a special "all" group)
    member this.SubscribeAll() : Task =
        task {
            logger.LogInformation("Client {ConnectionId} subscribing to ALL events",
                this.Context.ConnectionId)
            do! this.Groups.AddToGroupAsync(this.Context.ConnectionId, "all")
        }

    override this.OnConnectedAsync() =
        logger.LogInformation("Client connected: {ConnectionId}", this.Context.ConnectionId)
        base.OnConnectedAsync()

    override this.OnDisconnectedAsync(ex) =
        logger.LogInformation("Client disconnected: {ConnectionId}", this.Context.ConnectionId)
        SubscriptionTracker.removeConnection this.Context.ConnectionId
        base.OnDisconnectedAsync(ex)
