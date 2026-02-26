open Microsoft.AspNetCore.Builder
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open PollingService.Hubs
open PollingService.Polling

[<EntryPoint>]
let main args =
    let builder = WebApplication.CreateBuilder(args)

    // ──────────────────────────────────────────────
    // Services
    // ──────────────────────────────────────────────

    // SignalR with JSON serialization
    builder.Services
        .AddSignalR()
        .AddJsonProtocol()
    |> ignore

    // CORS — allow your frontend/other services to connect.
    // Tighten this for production!
    builder.Services.AddCors(fun opts ->
        opts.AddDefaultPolicy(fun policy ->
            policy
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
                .SetIsOriginAllowed(fun _ -> true)
            |> ignore))
    |> ignore

    // Register pollers — swap DemoPoller for your real pollers
    builder.Services.AddSingleton<IToolPoller, DemoPoller>() |> ignore

    // If you have multiple pollers, register them all:
    // builder.Services.AddSingleton<IToolPoller>(fun sp ->
    //     HttpToolPoller(config, sp.GetRequiredService<HttpClient>(),
    //                    sp.GetRequiredService<ILogger<HttpToolPoller>>()) :> IToolPoller)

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
    app.MapGet("/", fun () -> "Polling service is running. Connect to /events via SignalR.") |> ignore

    app.Run()
    0
