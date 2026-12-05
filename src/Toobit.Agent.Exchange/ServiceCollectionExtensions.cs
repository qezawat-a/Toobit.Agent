using Microsoft.Extensions.DependencyInjection;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Exchange;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddToobitExchange(this IServiceCollection services)
    {
        services.AddSingleton<IExchangeService, ToobitExchangeService>();
        return services;
    }
}
