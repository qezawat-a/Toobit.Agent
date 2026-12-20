using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Toobit.Agent.Brain.Plugins;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Brain;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the autonomous agent + Kernel with TradingPlugin (real function-calling).
    /// </summary>
    public static IServiceCollection AddToobitBrain(this IServiceCollection services)
    {
        services.AddSingleton<Kernel>(sp =>
        {
            var agentOptions = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
            var opts = agentOptions.Llm;
            var builder = Kernel.CreateBuilder();

            switch (opts.Provider.ToLowerInvariant())
            {
                case "openai":
                    if (!string.IsNullOrWhiteSpace(opts.ApiKey))
                    {
                        builder.AddOpenAIChatCompletion(
                            modelId: string.IsNullOrWhiteSpace(opts.Model) ? "gpt-4o" : opts.Model,
                            apiKey: opts.ApiKey,
                            orgId: opts.Organization);
                    }
                    break;

                case "azure":
                    if (!string.IsNullOrWhiteSpace(opts.ApiKey) && !string.IsNullOrWhiteSpace(opts.Endpoint))
                    {
                        builder.AddAzureOpenAIChatCompletion(
                            deploymentName: opts.Model,
                            endpoint: opts.Endpoint!,
                            apiKey: opts.ApiKey);
                    }
                    break;

                case "ollama":
                    // Requires: Microsoft.SemanticKernel.Connectors.Ollama
                    // builder.AddOllamaChatCompletion(opts.Model, new Uri(opts.Endpoint ?? "http://localhost:11434"));
                    break;

                case "custom":
                default:
                    // User can replace / extend this factory for any custom IChatCompletionService
                    break;
            }

            var kernel = builder.Build();

            if (agentOptions.Autonomous.Enabled && kernel.Services.GetService(typeof(IChatCompletionService)) is null)
            {
                throw new InvalidOperationException(
                    $"Autonomous agent is enabled but no chat completion service is registered for LLM provider '{opts.Provider}'. " +
                    "Configure Agent:Llm with a supported provider and credentials, or register a custom IChatCompletionService.");
            }

            // Pre-register the trading plugin (also re-registered in the hosted service for safety)
            var exchange = sp.GetService<IExchangeService>();
            if (exchange is not null && !kernel.Plugins.Contains("Trading"))
            {
                kernel.Plugins.AddFromObject(new TradingPlugin(exchange), "Trading");
            }

            return kernel;
        });

        services.AddHostedService<AutonomousAgentService>();
        return services;
    }
}
