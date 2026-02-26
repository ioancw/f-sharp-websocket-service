namespace PollingService.Domain

open System

/// Represents the different internal tools we poll
[<RequireQualifiedAccess>]
type ToolSource =
    | MarketData
    | RiskEngine
    | TradeBlotter
    | Custom of string

/// Severity levels for anomalies or alerts
[<RequireQualifiedAccess>]
type Severity =
    | Info
    | Warning
    | Critical

/// Core event types emitted by the polling service.
/// Add new cases here as you integrate more internal tools.
type PollingEvent =
    | DataUpdate of
        {| Source: ToolSource
           Key: string
           Value: string
           Timestamp: DateTimeOffset |}
    | Alert of
        {| Source: ToolSource
           Message: string
           Severity: Severity
           Timestamp: DateTimeOffset |}
    | ToolStatusChange of
        {| Source: ToolSource
           IsAvailable: bool
           Timestamp: DateTimeOffset |}
    | Heartbeat of DateTimeOffset

module PollingEvent =

    /// Channel name for SignalR routing. Subscribers can filter by channel.
    let channel (event: PollingEvent) =
        match event with
        | DataUpdate e -> $"data:{e.Source}"
        | Alert e -> $"alert:{e.Severity}"
        | ToolStatusChange e -> $"status:{e.Source}"
        | Heartbeat _ -> "heartbeat"

    /// Flat DTO for JSON serialization over the wire.
    /// SignalR will serialize this automatically.
    type EventDto =
        { EventType: string
          Channel: string
          Source: string
          Payload: string
          Timestamp: DateTimeOffset }

    let toDto (event: PollingEvent) : EventDto =
        let now = DateTimeOffset.UtcNow

        match event with
        | DataUpdate e ->
            { EventType = "DataUpdate"
              Channel = channel event
              Source = string e.Source
              Payload = $"{e.Key}={e.Value}"
              Timestamp = e.Timestamp }
        | Alert e ->
            { EventType = "Alert"
              Channel = channel event
              Source = string e.Source
              Payload = e.Message
              Timestamp = e.Timestamp }
        | ToolStatusChange e ->
            { EventType = "ToolStatusChange"
              Channel = channel event
              Source = string e.Source
              Payload = (if e.IsAvailable then "available" else "unavailable")
              Timestamp = e.Timestamp }
        | Heartbeat ts ->
            { EventType = "Heartbeat"
              Channel = "heartbeat"
              Source = "system"
              Payload = ""
              Timestamp = ts }
