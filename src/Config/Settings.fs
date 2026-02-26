namespace PollingService.Config

open System

/// Configuration for each tool we poll.
/// Bind from appsettings.json -> "PollingTargets" section.
[<CLIMutable>]
type PollingTargetConfig =
    { Name: string
      Url: string
      IntervalSeconds: int
      Enabled: bool }

/// Top-level polling configuration
[<CLIMutable>]
type PollingConfig =
    { Targets: PollingTargetConfig array
      HeartbeatIntervalSeconds: int }

    static member Default =
        { Targets = [||]
          HeartbeatIntervalSeconds = 30 }

/// CORS configuration
[<CLIMutable>]
type CorsConfig =
    { AllowedOrigins: string array }

    static member Default =
        { AllowedOrigins = [| "*" |] }
