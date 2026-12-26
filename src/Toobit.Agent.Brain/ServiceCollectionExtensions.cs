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
    public static IServiceCollection AddToobitBrain(this IServiceCollection services, bool registerBackgroundServices = true)
    {
        services.AddSingleton<MemoryStore>();
        services.AddSingleton<ChatHistoryStore>();
        services.AddSingleton<ChatService>();
        services.AddSingleton<Kernel>(sp =>
        {
            var agentOptions = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
            var opts = agentOptions.Llm;
            var builder = Kernel.CreateBuilder();

            var model = string.IsNullOrWhiteSpace(opts.Model) ? "gpt-4o" : opts.Model;

            switch ((opts.Provider ?? "custom").Trim().ToLowerInvariant())
            {
                case "openai":
                    if (!string.IsNullOrWhiteSpace(opts.Endpoint))
                    {
                        // OpenAI-compatible gateway / proxy with a custom base URL.
                        AddOpenAICompatible(builder, model, opts.Endpoint!, opts.ApiKey, opts.Organization);
                    }
                    else if (!string.IsNullOrWhiteSpace(opts.ApiKey))
                    {
                        builder.AddOpenAIChatCompletion(
                            modelId: model,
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
                    // Ollama serves an OpenAI-compatible API under /v1.
                    var ollama = string.IsNullOrWhiteSpace(opts.Endpoint) ? "http://localhost:11434" : opts.Endpoint!.TrimEnd('/');
                    if (!ollama.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                        ollama += "/v1";
                    AddOpenAICompatible(builder, opts.Model, ollama, opts.ApiKey ?? "ollama", null);
                    break;

                case "custom":
                default:
                    // Any OpenAI-compatible endpoint (OpenRouter, LM Studio, vLLM, DeepSeek, Groq, ...).
                    // Before this fix the "custom" provider (the default in appsettings.json)
                    // registered nothing, so the autonomous agent could never run or trade.
                    if (!string.IsNullOrWhiteSpace(opts.Endpoint))
                        AddOpenAICompatible(builder, model, opts.Endpoint!, opts.ApiKey, opts.Organization);
                    else if (!string.IsNullOrWhiteSpace(opts.ApiKey))
                        builder.AddOpenAIChatCompletion(modelId: model, apiKey: opts.ApiKey, orgId: opts.Organization);
                    break;
            }

            var kernel = builder.Build();

            var telegramChatEnabled = agentOptions.Telegram.Enabled &&
                !string.IsNullOrWhiteSpace(agentOptions.Telegram.BotToken);
            if (registerBackgroundServices &&
                (agentOptions.Autonomous.Enabled || telegramChatEnabled) &&
                kernel.Services.GetService(typeof(IChatCompletionService)) is null)
            {
                throw new InvalidOperationException(
                    $"Chat is enabled (autonomous agent or Telegram bot) but no chat completion service is registered for LLM provider '{opts.Provider}'. " +
                    "Configure Agent:Llm with a supported provider and credentials, or register a custom IChatCompletionService.");
            }

            // Pre-register the trading plugin (also re-registered in the hosted service for safety)
            var exchange = sp.GetService<IExchangeService>();
            if (exchange is not null && !kernel.Plugins.Contains("Trading"))
            {
                kernel.Plugins.AddFromObject(new TradingPlugin(exchange, sp.GetRequiredService<MemoryStore>()), "Trading");
            }

            var drawings = sp.GetService<IDrawingStore>();
            if (drawings is not null && !kernel.Plugins.Contains("Chart"))
            {
                kernel.Plugins.AddFromObject(new ChartPlugin(drawings, agentOptions.Telegram), "Chart");
            }

            return kernel;
        });

        if (registerBackgroundServices)
        {
            services.AddHostedService<AutonomousAgentService>();
            services.AddHostedService<TelegramBotService>();
        }
        return services;
    }

#pragma warning disable SKEXP0010 // custom OpenAI endpoint overload is marked experimental
    private static void AddOpenAICompatible(IKernelBuilder builder, string model, string endpoint, string? apiKey, string? organization)
        => builder.AddOpenAIChatCompletion(
            modelId: model,
            endpoint: new Uri(endpoint),
            apiKey: string.IsNullOrWhiteSpace(apiKey) ? "none" : apiKey,
            orgId: organization);
#pragma warning restore SKEXP0010
}
