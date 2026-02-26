open System
open Microsoft.AspNetCore.Builder
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open PollingService.Config
open PollingService.Hubs
open PollingService.Polling

[<EntryPoint>]
let main args =
    let builder = WebApplication.CreateBuilder(args)

    // ──────────────────────────────────────────────
    // Configuration
    // ──────────────────────────────────────────────

    let pollingConfig =
        let section = builder.Configuration.GetSection("Polling").Get<PollingConfig>()
        if box section |> isNull then PollingConfig.Default else section

    let corsConfig =
        let section = builder.Configuration.GetSection("Cors").Get<CorsConfig>()
        if box section |> isNull then CorsConfig.Default else section

    // ──────────────────────────────────────────────
    // Services
    // ──────────────────────────────────────────────

    // SignalR with JSON serialization
    builder.Services
        .AddSignalR()
        .AddJsonProtocol()
    |> ignore

    // CORS — configurable via appsettings.json "Cors:AllowedOrigins"
    builder.Services.AddCors(fun opts ->
        opts.AddDefaultPolicy(fun policy ->
            let p =
                policy
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials()

            if corsConfig.AllowedOrigins |> Array.contains "*" then
                p.SetIsOriginAllowed(fun _ -> true) |> ignore
            else
                p.WithOrigins(corsConfig.AllowedOrigins) |> ignore))
    |> ignore

    // Register polling configuration
    builder.Services.AddSingleton<PollingConfig>(pollingConfig) |> ignore

    // Register pollers — swap DemoPoller for your real pollers
    builder.Services.AddSingleton<IToolPoller, DemoPoller>() |> ignore

    // The background service that orchestrates everything
    builder.Services.AddHostedService<PollingBackgroundService>() |> ignore

    // HttpClient factory for pollers that need HTTP
    builder.Services.AddHttpClient() |> ignore

    // Health checks endpoint (useful for k8s/docker)
    builder.Services.AddHealthChecks() |> ignore

    // ──────────────────────────────────────────────
    // App pipeline
    // ──────────────────────────────────────────────

    let app = builder.Build()

    app.UseCors() |> ignore

    // Map the SignalR hub — clients connect to /events
    app.MapHub<EventHub>("/events") |> ignore

    // Health check endpoint
    app.MapHealthChecks("/health") |> ignore

    // Simple root endpoint for smoke testing
    app.MapGet("/", Func<string>(fun () -> "Polling service is running. Connect to /events via SignalR.")) |> ignore

    app.Run()
    0
