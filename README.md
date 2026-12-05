# Toobit.Agent

**Hybrid AI Trading Agent for Toobit Exchange**

Built on the most complete C# library (**Toobit.Net**) + official MCP C# SDK + Semantic Kernel.

---

## Architecture

```
AI Client (Claude / Cursor / etc.)
        │  MCP (stdio)
        ▼
┌─────────────────────────────────────┐
│         Toobit.Agent.Host           │
│  ┌─────────────┐  ┌──────────────┐  │
│  │  MCP Server │  │ Autonomous   │  │
│  │  (tools)    │  │ Agent Loop   │  │
│  └──────┬──────┘  └──────┬───────┘  │
│         │                │          │
│         └────────┬───────┘          │
│                  ▼                  │
│         Toobit.Agent.Exchange       │
│              (Toobit.Net)           │
└─────────────────────────────────────┘
                  │
                  ▼
            Toobit Exchange
         (Spot + USDT-M Futures)
```

## Features

- **Full power of Toobit.Net** – REST + WebSockets, Spot + USDT-M Futures
- **MCP Server** – 20+ tools for natural language control from Claude / Cursor
- **Autonomous background agent** – optional loop that monitors markets and decides actions
- **Custom LLM support** – OpenAI, Azure OpenAI, Ollama, or your own provider
- **No artificial limits** – exposes everything the exchange allows
- **.NET 9**

## Requirements

- .NET 9 SDK
- Toobit API Key + Secret (create on https://www.toobit.com)

## Quick Start

```bash
# 1. Clone / open the solution
cd Toobit.Agent

# 2. Restore & build
dotnet restore
dotnet build

# 3. Configure credentials
# Edit src/Toobit.Agent.Host/appsettings.json
# or set environment variables:
#   Agent__Toobit__ApiKey=your_key
#   Agent__Toobit__ApiSecret=your_secret

# 4. Run (MCP mode)
dotnet run --project src/Toobit.Agent.Host
```

### Claude Desktop / Cursor MCP config

```json
{
  "mcpServers": {
    "toobit-agent": {
      "command": "dotnet",
      "args": ["run", "--project", "/absolute/path/to/Toobit.Agent/src/Toobit.Agent.Host"],
      "env": {
        "Agent__Toobit__ApiKey": "YOUR_API_KEY",
        "Agent__Toobit__ApiSecret": "YOUR_API_SECRET"
      }
    }
  }
}
```

## Configuration

All settings live under the `Agent` section in `appsettings.json`.

| Section | Key | Description |
|---------|-----|-------------|
| `Toobit` | `ApiKey` / `ApiSecret` | Exchange credentials |
| `Llm` | `Provider` | `openai`, `azure`, `ollama`, `custom` |
| `Llm` | `Model` / `ApiKey` / `Endpoint` | LLM connection |
| `Autonomous` | `Enabled` | Turn background agent on/off |
| `Autonomous` | `WatchSymbols` | Symbols to monitor |
| `Autonomous` | `SystemPrompt` | Strategy instructions |
| `Mcp` | `Enabled` | Enable MCP server |

## Available MCP Tools

**Market**
- `GetTicker`, `GetAllTickers`, `GetOrderBook`, `GetKlines`
- `GetMarkPrice`, `GetFundingRate`

**Account**
- `GetAccountSummary`, `GetBalances`, `GetPositions`

**Spot**
- `PlaceSpotOrder`, `CancelSpotOrder`, `GetOpenSpotOrders`

**Futures**
- `PlaceFuturesOrder`, `CancelFuturesOrder`, `GetOpenFuturesOrders`
- `SetLeverage`, `SetMarginType`, `ClosePosition`

## Project Structure

```
Toobit.Agent/
├── src/
│   ├── Toobit.Agent.Core/        # Options, models, IExchangeService
│   ├── Toobit.Agent.Exchange/    # Toobit.Net implementation
│   ├── Toobit.Agent.Mcp/         # MCP tool definitions
│   ├── Toobit.Agent.Brain/       # Semantic Kernel + autonomous loop
│   └── Toobit.Agent.Host/        # Entry point
└── README.md
```

## Next Steps / Extending

1. Add more MCP tools (batch orders, trade history, etc.) by extending `ToobitMcpTools`.
2. Improve the autonomous agent with proper function calling / tool use.
3. Plug your preferred LLM by extending the `AddToobitBrain` switch.
4. Add risk rules or confirmation gates if desired (currently none by design).

## References

- [Toobit.Net](https://github.com/JKorf/Toobit.Net)
- [Toobit Agent Kit](https://github.com/toobit-docs/agent-kit)
- [Toobit MCP Docs](https://api-docs.toobit.com/agent/mcp-server.html)
- [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk)

---

**Disclaimer**: This is a powerful trading agent. Use at your own risk. Always test with small amounts or a sub-account first.
