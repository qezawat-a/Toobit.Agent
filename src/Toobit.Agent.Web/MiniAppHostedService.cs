using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Web;

/// <summary>
/// Runs the Kestrel Mini App host inside the main agent process: serves the
/// vendored OpenTick page, enforces Telegram session auth + the
/// X-OpenTick POST header, and broadcasts agent drawing/view changes to
/// open SSE sessions. Binds 0.0.0.0 on Agent:Web:Port (or $PORT).
/// </summary>
public sealed class MiniAppHostedService : BackgroundService
{
    private readonly IExchangeService _exchange;
    private readonly IOptions<AgentOptions> _options;
    private readonly IDrawingStore _drawings;
    private readonly TelegramAuthService _auth;
    private readonly QuoteService _quotes;
    private readonly AlertService _alerts;
    private readonly ReplayService _replay;
    private readonly KlineCache _klines;
    private readonly PositionRegistry _registry;
    private readonly SseHub _hub;
    private readonly ILogger<MiniAppHostedService> _logger;
    private readonly ILoggerFactory _loggerFactory;

    public MiniAppHostedService(
        IExchangeService exchange,
        IOptions<AgentOptions> options,
        IDrawingStore drawings,
        TelegramAuthService auth,
        QuoteService quotes,
        AlertService alerts,
        ReplayService replay,
        KlineCache klines,
        PositionRegistry registry,
        SseHub hub,
        ILogger<MiniAppHostedService> logger,
        ILoggerFactory loggerFactory)
    {
        _exchange = exchange;
        _options = options;
        _drawings = drawings;
        _auth = auth;
        _quotes = quotes;
        _alerts = alerts;
        _replay = replay;
        _klines = klines;
        _registry = registry;
        _hub = hub;
        _logger = logger;
        _loggerFactory = loggerFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = _options.Value;
        var port = opts.Web.Port;
        if (int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var envPort) && envPort > 0)
            port = envPort;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = Array.Empty<string>() });
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        builder.Services.AddSingleton(_exchange);
        builder.Services.AddSingleton(_options);
        builder.Services.AddSingleton(_drawings);
        builder.Services.AddSingleton(_auth);
        builder.Services.AddSingleton(_quotes);
        builder.Services.AddSingleton(_alerts);
        builder.Services.AddSingleton(_replay);
        builder.Services.AddSingleton(_klines);
        builder.Services.AddSingleton(_registry);
        builder.Services.AddSingleton(_hub);
        builder.Services.AddSingleton(_loggerFactory);

        var app = builder.Build();

        // Auth gate for everything under /api (health + auth are open).
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            if (path.StartsWith("/api/", StringComparison.Ordinal) &&
                path != "/api/health" && path != "/api/auth/telegram")
            {
                var token = ctx.Request.Headers["X-OpenTick-Token"].FirstOrDefault()
                            ?? ctx.Request.Query["token"].FirstOrDefault();
                if (!_auth.TryValidateToken(token, out var userId))
                {
                    ctx.Response.StatusCode = 401;
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.WriteAsync(
                        JsonSerializer.Serialize(new { ok = false, error = "unauthorized: open the Mini App from Telegram and authenticate" }),
                        stoppingToken);
                    return;
                }
                ctx.Items["uid"] = userId;
                if (HttpMethods.IsPost(ctx.Request.Method) && !ctx.Request.Headers.ContainsKey("X-OpenTick"))
                {
                    ctx.Response.StatusCode = 403;
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.WriteAsync(
                        JsonSerializer.Serialize(new { ok = false, error = "missing X-OpenTick header" }),
                        stoppingToken);
                    return;
                }
            }
            await next();
        });

        app.MapMiniApp();

        var wwwroot = ResolveWwwroot();
        if (wwwroot is not null)
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(wwwroot),
                ServeUnknownFileTypes = false
            });
            app.MapFallbackToFile("/index.html");
        }
        else
        {
            app.MapGet("/", () => "Toobit.Agent Mini App: wwwroot/index.html not found in this build.");
            _logger.LogWarning("Mini App wwwroot not found; only the API is being served");
        }

        // Agent -> Mini App live updates.
        _drawings.Changed += (userId, symbolId, list) =>
        {
            var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["drawings"] = new Dictionary<string, object?> { [symbolId.ToString()] = list },
                ["quotes"] = Array.Empty<object>(),
                ["events"] = Array.Empty<object>(),
                ["account"] = null
            });
            _hub.Publish(userId, payload);
        };
        _drawings.ViewChanged += (userId, symbolId, tf) =>
        {
            var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["view"] = new { symbolId, tf },
                ["quotes"] = Array.Empty<object>(),
                ["events"] = Array.Empty<object>(),
                ["account"] = null
            });
            _hub.Publish(userId, payload);
        };

        await app.StartAsync(stoppingToken);
        _logger.LogInformation(
            "Mini App web host listening on 0.0.0.0:{Port} (auth required: {RequireAuth}, trading: {TradingEnabled})",
            port, _auth.RequireAuth, opts.Web.TradingEnabled);

        var poller = _quotes.RunLoopAsync(stoppingToken);
        try
        {
            await app.WaitForShutdownAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // shutdown in progress
        }
        finally
        {
            try
            {
                await app.StopAsync(CancellationToken.None);
            }
            catch
            {
                // best effort
            }
            try
            {
                await poller;
            }
            catch
            {
                // poller stops with the host
            }
            await app.DisposeAsync();
        }
    }

    private static string? ResolveWwwroot()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"),
            Path.Combine(Directory.GetCurrentDirectory(), "src", "Toobit.Agent.Web", "wwwroot")
        };
        foreach (var c in candidates)
        {
            if (File.Exists(Path.Combine(c, "index.html")))
                return c;
        }
        return null;
    }
}
