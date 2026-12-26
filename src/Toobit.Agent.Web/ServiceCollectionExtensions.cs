using Microsoft.Extensions.DependencyInjection;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Web;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Mini App services. The drawing store is always registered
    /// (the agent's chart tools and MCP tools use it even in stdio mode);
    /// the Kestrel hosted service only when <paramref name="registerHostedService"/>.
    /// </summary>
    public static IServiceCollection AddToobitWeb(this IServiceCollection services, bool registerHostedService = true)
    {
        services.AddSingleton<IDrawingStore, ChartDrawingStore>();
        services.AddSingleton<TelegramAuthService>();
        services.AddSingleton<AlertService>();
        services.AddSingleton<ReplayService>();
        services.AddSingleton<QuoteService>();
        services.AddSingleton<KlineCache>();
        services.AddSingleton<PositionRegistry>();
        services.AddSingleton<SseHub>();
        if (registerHostedService)
            services.AddHostedService<MiniAppHostedService>();
        return services;
    }
}
