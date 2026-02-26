namespace PollingService.Hubs

open Microsoft.AspNetCore.SignalR
open Microsoft.Extensions.Logging
open System.Threading.Tasks

/// SignalR Hub that clients connect to for receiving events.
///
/// Clients can:
///   - Subscribe to specific channels (e.g., "data:MarketData", "alert:Critical")
///   - Unsubscribe from channels
///   - Receive events via the "ReceiveEvent" method
///
/// Example JS client:
///   const connection = new signalR.HubConnectionBuilder()
///       .withUrl("https://localhost:5001/events")
///       .build();
///   
///   connection.on("ReceiveEvent", (event) => console.log(event));
///   await connection.start();
///   await connection.invoke("Subscribe", "data:MarketData");
///
type EventHub(logger: ILogger<EventHub>) =
    inherit Hub()

    /// Subscribe the calling client to a named channel.
    /// Uses SignalR Groups under the hood for efficient fan-out.
    member this.Subscribe(channel: string) : Task =
        task {
            logger.LogInformation("Client {ConnectionId} subscribing to {Channel}",
                this.Context.ConnectionId, channel)
            do! this.Groups.AddToGroupAsync(this.Context.ConnectionId, channel)
        }

    /// Unsubscribe from a channel
    member this.Unsubscribe(channel: string) : Task =
        task {
            logger.LogInformation("Client {ConnectionId} unsubscribing from {Channel}",
                this.Context.ConnectionId, channel)
            do! this.Groups.RemoveFromGroupAsync(this.Context.ConnectionId, channel)
        }

    /// Subscribe to all events (joins a special "all" group)
    member this.SubscribeAll() : Task =
        task {
            logger.LogInformation("Client {ConnectionId} subscribing to ALL events",
                this.Context.ConnectionId)
            do! this.Groups.AddToGroupAsync(this.Context.ConnectionId, "all")
        }

    override this.OnConnectedAsync() =
        task {
            logger.LogInformation("Client connected: {ConnectionId}", this.Context.ConnectionId)
            do! base.OnConnectedAsync()
        }

    override this.OnDisconnectedAsync(ex) =
        task {
            logger.LogInformation("Client disconnected: {ConnectionId}", this.Context.ConnectionId)
            do! base.OnDisconnectedAsync(ex)
        }
