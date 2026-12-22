namespace Toobit.Agent.Core.Configuration;

/// <summary>
/// Root configuration for the Toobit Agent.
/// </summary>
public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>
    /// Toobit API credentials.
    /// </summary>
    public ToobitCredentialsOptions Toobit { get; set; } = new();

    /// <summary>
    /// LLM / Brain configuration (custom provider).
    /// </summary>
    public LlmOptions Llm { get; set; } = new();

    /// <summary>
    /// Autonomous background agent settings.
    /// </summary>
    public AutonomousOptions Autonomous { get; set; } = new();

    /// <summary>
    /// MCP server settings.
    /// </summary>
    public McpOptions Mcp { get; set; } = new();
}

public sealed class ToobitCredentialsOptions
{
    /// <summary>
    /// Toobit API Key.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Toobit API Secret.
    /// </summary>
    public string ApiSecret { get; set; } = string.Empty;

    /// <summary>
    /// Optional: Override base URL (leave empty for official production).
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Optional: Override the WebSocket stream URL (e.g. wss://stream.toobit.com).
    /// Only used together with <see cref="BaseUrl"/>; when empty the official
    /// stream address is kept, because a REST https:// URL is not a valid
    /// WebSocket address.
    /// </summary>
    public string? SocketUrl { get; set; }
}

public sealed class LlmOptions
{
    /// <summary>
    /// Provider name: "openai", "azure", "anthropic", "ollama", "custom", etc.
    /// </summary>
    public string Provider { get; set; } = "custom";

    /// <summary>
    /// Model identifier (e.g. "gpt-4o", "claude-3-5-sonnet", "llama3.1").
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// API Key for the LLM provider.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Endpoint / Base URL (required for Azure, Ollama, custom).
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// Optional organization / project id.
    /// </summary>
    public string? Organization { get; set; }

    /// <summary>
    /// Temperature for generation.
    /// </summary>
    public float Temperature { get; set; } = 0.2f;

    /// <summary>
    /// Max tokens for responses.
    /// </summary>
    public int MaxTokens { get; set; } = 4096;
}

public sealed class AutonomousOptions
{
    /// <summary>
    /// Enable the background autonomous agent loop.
    /// </summary>
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// Polling / decision interval in seconds.
    /// </summary>
    public int IntervalSeconds { get; set; } = 30;

    /// <summary>
    /// Symbols the autonomous agent should watch (e.g. "BTCUSDT", "BTC-SWAP-USDT").
    /// </summary>
    public List<string> WatchSymbols { get; set; } = new();

    /// <summary>
    /// System prompt / strategy instructions for the autonomous agent.
    /// </summary>
    public string SystemPrompt { get; set; } = """
        You are a professional trading agent operating on the Toobit exchange.
        You have full access to market data, account information, and trading endpoints.
        Analyze the current market state and account positions, then take the best actions
        according to the strategy defined by the user. Be precise and use the available tools.
        """;
}

public sealed class McpOptions
{
    /// <summary>
    /// Enable the MCP server (stdio).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Server name reported to MCP clients.
    /// </summary>
    public string ServerName { get; set; } = "toobit-agent";

    /// <summary>
    /// Server version.
    /// </summary>
    public string ServerVersion { get; set; } = "1.0.0";

    /// <summary>
    /// When true, all write tools are disabled (equivalent to the official
    /// MCP server's read-only mode).
    /// </summary>
    public bool ReadOnly { get; set; }
}
