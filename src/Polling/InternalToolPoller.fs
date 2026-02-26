namespace PollingService.Polling

open System
open System.Net.Http
open System.Threading.Tasks
open Microsoft.Extensions.Logging
open PollingService.Domain
open PollingService.Config

/// Interface for polling a single internal tool.
/// Implement one of these per tool you want to integrate.
type IToolPoller =
    abstract member ToolSource: ToolSource
    abstract member Interval: TimeSpan
    abstract member Poll: unit -> Task<PollingEvent list>

/// Example poller that hits an HTTP endpoint.
/// Replace the body of Poll() with your actual tool integration.
type HttpToolPoller(config: PollingTargetConfig, httpClient: HttpClient, logger: ILogger) =

    let toolSource =
        match config.Name.ToLowerInvariant() with
        | "marketdata" -> ToolSource.MarketData
        | "riskengine" -> ToolSource.RiskEngine
        | "tradeblotter" -> ToolSource.TradeBlotter
        | name -> ToolSource.Custom name

    interface IToolPoller with
        member _.ToolSource = toolSource
        member _.Interval = TimeSpan.FromSeconds(float config.IntervalSeconds)

        member _.Poll() =
            task {
                try
                    logger.LogDebug("Polling {Tool} at {Url}", config.Name, config.Url)

                    // ──────────────────────────────────────────────
                    // 🔧 REPLACE THIS with your actual tool call.
                    //    e.g. hit an internal REST API, read from
                    //    a database, call a gRPC service, etc.
                    // ──────────────────────────────────────────────
                    let! response = httpClient.GetStringAsync(config.Url)

                    // Parse the response and convert to domain events.
                    // This is a placeholder — you'd parse your actual payload here.
                    let event =
                        DataUpdate
                            {| Source = toolSource
                               Key = "raw_response"
                               Value = response[.. min 499 (response.Length - 1)]
                               Timestamp = DateTimeOffset.UtcNow |}

                    return [ event ]

                with ex ->
                    logger.LogWarning(ex, "Failed to poll {Tool}", config.Name)

                    // Emit a status event so subscribers know a tool is down
                    return
                        [ ToolStatusChange
                              {| Source = toolSource
                                 IsAvailable = false
                                 Timestamp = DateTimeOffset.UtcNow |}
                          Alert
                              {| Source = toolSource
                                 Message = $"Polling failed: {ex.Message}"
                                 Severity = Severity.Warning
                                 Timestamp = DateTimeOffset.UtcNow |} ]
            }


/// A simple in-memory poller for testing without real tools.
/// Connect to /events and you'll see heartbeats + fake data.
type DemoPoller() =
    let rng = Random()

    interface IToolPoller with
        member _.ToolSource = ToolSource.MarketData
        member _.Interval = TimeSpan.FromSeconds(5.0)

        member _.Poll() =
            task {
                let fakeRate = 4.25 + (rng.NextDouble() - 0.5) * 0.1

                return
                    [ DataUpdate
                          {| Source = ToolSource.MarketData
                             Key = "GBP_10Y"
                             Value = $"%.4f{fakeRate}"
                             Timestamp = DateTimeOffset.UtcNow |} ]
            }
