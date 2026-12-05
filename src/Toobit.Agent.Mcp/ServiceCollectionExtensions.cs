using Microsoft.Extensions.DependencyInjection;
using Toobit.Agent.Mcp.Tools;

namespace Toobit.Agent.Mcp;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddToobitMcpTools(this IServiceCollection services)
    {
        services.AddSingleton<AuditLog>();
        return services;
    }
}
