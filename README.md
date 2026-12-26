# Toobit.Agent

Hybrid AI trading agent for Toobit, built on the official **Toobit.Net 4.11.0** C# library, the official **MCP C# SDK**, and **Semantic Kernel**.

This repository follows the documented Toobit surfaces rather than hand-written REST calls:

- [`JKorf/Toobit.Net`](https://github.com/JKorf/Toobit.Net) for all REST/WebSocket operations.
- [`toobit-docs/agent-skills`](https://github.com/toobit-docs/agent-skills) for the embedded agent skills under `skills/`.
- [`api-docs.toobit.com/agent/mcp-server.html`](https://api-docs.toobit.com/agent/mcp-server.html) for the official MCP tool names and symbol conventions.

> **Current status:** this is a **C# / .NET 11** app (Telegram bot + autonomous
> agent + MCP tools) **with the live Telegram Mini App built in**: a Kestrel
> web host serves the vendored OpenTick chart (MIT) with live Toobit data
> (candles, depth, quotes over SSE), all 8 indicators, real spot/USDT-M
> futures trading from the UI, and server-side drawings the agent can create
> and edit live (`chart_draw` and friends). Open it with the bot's `/chart`
> command once `Agent:Web:PublicUrl` is set. See "Telegram Mini App" below.

## Architecture

```
AI client (Claude / Cursor / any MCP client)
        │ MCP over stdio
        ▼
┌──────────────────────────────────────┐
│           Toobit.Agent.Host          │
│  ┌─────────────┐  ┌───────────────┐  │
│  │ MCP server  │  │ Autonomous    │  │
│  │ (58 tools)  │  │ agent loop    │  │
│  └──────┬──────┘  └──────┬────────┘  │
│                ┌──────────────────┐  │
│  Telegram ───▶ │ Mini App :8080   │  │  (Kestrel, same process)
│   /chart       │ chart+trading UI │  │
│         └────────┬───────┘           │
│                  ▼                   │
│        Toobit.Agent.Core             │
│        IExchangeService              │
│                  │                   │
│        Toobit.Agent.Exchange         │
│        (Toobit.Net 4.11.0)            │
└──────────────────────────────────────┘
                  │
                  ▼
          Toobit Spot + USDT-M Futures
```

## Official alignment

- **Exchange library:** `Toobit.Net` `4.11.0` (latest official NuGet/repo release).
- **Symbol formats:** spot `BTCUSDT`, USDT-M futures `BTC-SWAP-USDT`.
- **Futures sides:** `BUY_OPEN`, `SELL_OPEN`, `BUY_CLOSE`, `SELL_CLOSE`.
- **Futures market orders:** sent as `FuturesNewOrderType.Limit` with `PriceType.Market`, exactly as the official `ToobitRestClientUsdtFuturesApiShared` adapter does.
- **Batch STOP orders:** rejected by `futures_batch_orders` because the official `ToobitFuturesOrderRequest` has no `stopPrice` field; use `futures_place_order` for STOP orders.
- **Returned models:** official `Toobit.Net.Objects.Models` types directly. No custom response mappings.
- **MCP names:** the official names from the Toobit MCP documentation (`market_*`, `spot_*`, `futures_*`, `account_*`, `system_get_capabilities`, `trade_get_history`).
- **Skills:** the three official Toobit agent skills are embedded verbatim under `skills/`. The official Toobit.Net C# skill is under `.claude/skills/toobit-net/`.

### Official MCP tools implemented (58)

| Group | Tools |
|---|---|
| Market | `market_get_server_time`, `market_get_exchange_info`, `market_get_depth`, `market_get_trades`, `market_get_klines`, `market_get_ticker_24hr`, `market_get_ticker_price`, `market_get_book_ticker`, `market_get_index_klines`, `market_get_mark_price`, `market_get_mark_price_klines`, `market_get_funding_rate`, `market_get_funding_rate_history`, `market_get_contract_ticker_24hr`, `market_get_contract_ticker_price`, `market_get_index_price`, `market_get_risk_limits` |
| Spot | `spot_place_order`, `spot_place_order_test`, `spot_batch_orders`, `spot_cancel_order`, `spot_cancel_open_orders`, `spot_cancel_order_by_ids`, `spot_get_order`, `spot_get_open_orders`, `spot_get_trade_orders`, `spot_get_fills` |
| Futures | `futures_place_order`, `futures_batch_orders`, `futures_cancel_order`, `futures_cancel_all_orders`, `futures_cancel_order_by_ids`, `futures_get_order`, `futures_get_open_orders`, `futures_get_history_orders`, `futures_get_positions`, `futures_set_leverage`, `futures_get_leverage`, `futures_set_margin_type`, `futures_set_trading_stop`, `futures_flash_close`, `futures_reverse_position`, `futures_adjust_margin`, `futures_get_balance`, `futures_get_fills`, `futures_get_commission_rate`, `futures_get_balance_flow` |
| Account | `account_get_info`, `account_get_balance_flow`, `account_get_sub_accounts`, `account_sub_transfer`, `account_check_api_key`, `account_withdraw`, `account_get_deposit_address`, `account_get_deposit_orders`, `account_get_withdraw_orders` |
| System / local | `system_get_capabilities`, `trade_get_history` |

`trade_get_history` is a local JSONL audit log maintained by this server; it does not call an undocumented Toobit endpoint.

### Official tools not exposed

`Toobit.Net 4.11.0` has no public client method for these official MCP tools, so they are intentionally omitted rather than guessed:

`market_get_merged_depth`, `market_get_open_interest`, `market_get_long_short_ratio`, `market_get_insurance_fund`, `futures_amend_order`, `futures_get_history_positions`, `futures_auto_add_margin`, `futures_get_today_pnl`.

## Requirements

- **.NET 11 SDK** (the projects target `net11.0`)
- **System libraries** the .NET runtime links against: glibc, ICU (`libicu`),
  C++ runtime (`libstdc++` / `gcc-libs`), zlib, OpenSSL, Kerberos (`krb5-libs`,
  RHEL-family only), CA certificates — installed in Step 1 below
- **Toobit API key + secret** for account/trading tools (public market tools work
  without credentials)
- **An LLM** — OpenAI, Azure OpenAI, Ollama, or any OpenAI-compatible `custom`
  endpoint (OpenRouter, DeepSeek, Groq, LM Studio, …) with model + API key
- **Node.js only if** you also want to run the embedded `toobit` CLI skills
- Docker is optional (alternative way to build/run, see Step 5)

## Installation

Works the same on a bare-metal install, a VPS, a container (no `sudo` needed
when you are already root), and inside a glibc Linux userland such as
`proot-distro` / `chroot` (see the Termux section below — never install .NET
directly in Android's Termux itself).

### Step 1 — System dependencies

**Debian / Ubuntu** (apt):

```bash
sudo apt update
sudo apt install -y ca-certificates curl git tar libicu-dev libstdc++6 zlib1g libssl3
```

**Fedora / RHEL / Rocky / AlmaLinux** (dnf):

```bash
sudo dnf install -y ca-certificates curl git glibc krb5-libs libgcc libicu libstdc++ openssl-libs tzdata zlib
```

**Arch Linux** (pacman):

```bash
sudo pacman -Syu --needed ca-certificates curl git tar icu gcc-libs zlib openssl
```

Drop `sudo` when running as root (most containers and proot-distro sessions).

### Step 2 — Install the .NET 11 SDK

Pick **one** option.

**Option A — distro package** (where your repos carry .NET 11):

```bash
# Debian/Ubuntu (newer releases; needs the universe repo on Ubuntu)
sudo apt install -y dotnet-sdk-11.0
# Fedora
sudo dnf install -y dotnet-sdk-11.0
# Arch
sudo pacman -S dotnet-sdk
```

If your package manager cannot find an 11.0 SDK (common on RHEL-family and older
Debian/Ubuntu), use Option B — it works on every glibc distro:

**Option B — official install script** (per-user install, no root needed):

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh && bash /tmp/dotnet-install.sh --channel 11.0 --install-dir "$HOME/.dotnet"
```

```
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet restore && dotnet build -c Release
```

Telegram start command:

```
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet run --project src/Toobit.Agent.Host -c Release -- --cli
```


Notes:

- System-wide script install: use `--install-dir /usr/share/dotnet` with
  `sudo`, then `export PATH="$PATH:/usr/share/dotnet"`.
- If `dotnet` is still `command not found` after a distro-package install, add
  `export PATH="$PATH:/usr/share/dotnet"` to `~/.bashrc`.
- Inside `proot-distro`, each `login` starts a fresh shell — add the `PATH`
  export from Step 3 to `~/.bashrc` so `dotnet` is found automatically; the SDK
  stays installed in the distro between sessions.

### Step 3 — Clone and build

```bash
git clone https://github.com/qezawat-a/Toobit.Agent.git
cd Toobit.Agent
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet restore && dotnet build -c Release
```

The host reads `appsettings.json` from its **output directory**
(`src/Toobit.Agent.Host/bin/Release/net11.0/`), and `dotnet build` copies it
there — rebuild after editing `src/Toobit.Agent.Host/appsettings.json`, or
prefer environment variables (Step 4) so no rebuild is needed.

### Step 4 — Configure (environment variables)

```bash
# Telegram bot (from @BotFather) — required for the Telegram bot:
export Agent__Telegram__BotToken=123456:ABC...
export Agent__Telegram__AllowedUserIds=123456789   # your Telegram user ID (optional)
# Classic equivalents for container panels (Railway, Enzo, …) that do not
# accept double-underscore names — uncomment and use these instead:
# export TELEGRAM_BOT_TOKEN=123456:ABC...
# export TELEGRAM_ALLOWED_USER_IDS=123456789

# LLM — provider/model/key/endpoint (required for chat + autonomous loop):
export Agent__Llm__Provider=custom                 # openai | azure | ollama | custom
export Agent__Llm__Model=gpt-4o
export Agent__Llm__ApiKey=...
export Agent__Llm__Endpoint=https://api.example.com/v1   # required for custom/ollama/azure

# Toobit account/trading (optional; public market tools work without):
export Agent__Toobit__ApiKey=...
export Agent__Toobit__ApiSecret=...

# Background autonomous loop (optional):
export Agent__Autonomous__Enabled=true
export Agent__Autonomous__IntervalSeconds=30         # cycle interval (default 30)
export Agent__Autonomous__WatchSymbols="BTC-SWAP-USDT,ETH-SWAP-USDT"
# export Agent__Autonomous__SystemPrompt="..."        # strategy prompt (default in appsettings.json)

# Other tuning (optional — all default to appsettings.json values):
export Agent__Llm__Temperature=0.2                   # default 0.2
export Agent__Llm__MaxTokens=4096                    # default 4096
# export Agent__Llm__Organization=...                # OpenAI org/project id
export Agent__Mcp__Enabled=false                     # true = MCP stdio server (local clients only)
export Agent__Mcp__ReadOnly=false                    # true = block every write/trading tool
export Agent__Chat__MaxHistoryMessages=20            # default 20
export Agent__Telegram__PollTimeoutSeconds=30        # long-poll timeout 0-50 (default 30)
# export Agent__Telegram__Enabled=true               # default true
# export Agent__Telegram__ApiUrl=https://api.telegram.org   # Bot API mirror
# export Agent__Telegram__Proxy=http://host:port     # HTTP(S) proxy for Telegram
# export Agent__Toobit__BaseUrl=...                  # custom REST base URL
# export Agent__Toobit__SocketUrl=...                # custom WebSocket URL

# Telegram Mini App web host (live chart + trading UI):
export Agent__Web__Enabled=true                      # default true
export Agent__Web__PublicUrl=https://your-domain     # public HTTPS URL (/chart button)
# export Agent__Web__Port=8080                       # bind port (panel $PORT overrides)
# export Agent__Web__TradingEnabled=true             # false = UI orders blocked (kill-switch)
# export Agent__Web__RequireTelegramAuth=true        # unset = auto (on with token+allow-list)
# Classic equivalents also accepted: WEB_ENABLED, WEB_PORT, WEB_PUBLIC_URL,
# WEB_TRADING_ENABLED, WEB_REQUIRE_TELEGRAM_AUTH, WEB_DATA_DIR
```

> **Containers (Railway, Enzo, …):** only the four Telegram settings have
> classic `TELEGRAM_*` fallback names (`TELEGRAM_BOT_TOKEN`,
> `TELEGRAM_ALLOWED_USER_IDS`, `TELEGRAM_API_URL`, `TELEGRAM_PROXY`). Every
> other setting — LLM, Toobit, Autonomous, Chat, MCP, including
> `Temperature`, `MaxTokens`, `IntervalSeconds`, `WatchSymbols`,
> `MaxHistoryMessages`, `PollTimeoutSeconds` — must use the `Agent__*` names
> shown above (double underscores, e.g. `Agent__Llm__Temperature`).
> The Mini App settings also accept classic names (`WEB_ENABLED`,
> `WEB_PUBLIC_URL`, `WEB_TRADING_ENABLED`, …) as fallbacks.

Never commit these values — keep them in your shell environment, a systemd
`EnvironmentFile`, your container orchestrator's secrets, or an untracked
local env file.

### Step 5 — Start

Telegram bot + autonomous loop + MCP stdio all run in the default host:

```bash
# After the Release build in Step 3:
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet src/Toobit.Agent.Host/bin/Release/net11.0/Toobit.Agent.Host.dll

# …or build-and-run in one step:
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet run --project src/Toobit.Agent.Host -c Release

# Interactive CLI chat instead of Telegram/MCP background mode:
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet run --project src/Toobit.Agent.Host -c Release -- --cli
```

### Docker / Docker Compose deployment

The image is built without any `appsettings*.json` or `.env` files, so local
secrets are not baked into the image; all configuration comes from environment
variables at runtime.

```bash
# On the server, from the repo root:
cp .env.docker.example .env
nano .env                                  # fill Telegram / LLM / Toobit values
docker compose up -d --build               # builds the image and starts the container
docker compose logs -f --tail=100          # follow stderr logs
```

Data under `~/.toobit-agent` (Telegram owner, chat history, memory, trade
audit log, Mini App drawings/alerts) is stored in the named volume
`toobit-data`, so it survives redeploys. The Mini App web host listens on
container port **8080**, published to host port `${WEB_HOST_PORT:-8080}`.
Telegram requires a public **HTTPS** URL for Mini Apps: put your reverse
proxy / panel domain TLS in front of that port and set `WEB_PUBLIC_URL` to
it (the bot's `/chart` button points there).

Useful operations:

```bash
docker compose ps                          # container status
docker compose restart                     # restart without rebuilding
docker compose up -d --build               # rebuild after git pull
docker compose down                        # stop (named volume is kept)
docker compose down -v                     # stop and delete all persisted data
```

Plain `docker run` equivalent (still uses the named volume):

```bash
docker build -t toobit-agent .
docker run -d --name toobit-agent --restart unless-stopped \
  --env-file .env \
  -v toobit-data:/root/.toobit-agent \
  toobit-agent

docker logs -f --tail=100 toobit-agent
```

Troubleshooting:

- `Could not resolve host` / image pull fails: the server cannot reach
  `mcr.microsoft.com` or NuGet during build; configure a registry/NuGet mirror
  or build the image on a machine with access and `docker save` / `docker load`
  it onto the server.
- `Telegram polling error` or timeout: set `TELEGRAM_PROXY` or a Bot API mirror
  in `TELEGRAM_API_URL`, then `docker compose restart`.
- `LLM` errors: check `LLM_PROVIDER`, `LLM_ENDPOINT`, `LLM_MODEL`, `LLM_API_KEY`;
  the autonomous/Telegram brain must be a tool-calling model.
- Bot says two copies are polling (HTTP 409): stop the old instance
  (`docker compose down` or another server/Termux copy) and keep only one.
- Mini App shows a red error / candles never load: open it **from the
  Telegram `/chart` button** (plain browser visits have no Telegram
  `initData`); check the user is in `TELEGRAM_ALLOWED_USER_IDS`, and that
  `WEB_PUBLIC_URL` is the exact public `https://` URL serving port 8080
  (an `http://` or wrong-port URL breaks the WebApp). `401 unauthorized`
  in the logs = auth token missing/invalid — reopen the Mini App.
- Orders from the UI are rejected with "Live trading is disabled":
  `WEB_TRADING_ENABLED=false` or read-only mode (`MCP_READ_ONLY=true`) is
  blocking writes — flip the kill-switch only when you mean to trade live.

Logs go to **stderr**, so stdout stays a clean MCP stdio channel.

### Deploy on Altare (container panel or SSH)

Altare has no .NET entry in its **Software** language list (Node, Python, Go,
Rust, C++, … — none of those is C#), and its **Template** tab is for ready-made
sites. Do not pick either. Deploy this repo instead:

1. **New app → GitHub tab** (or the "deploy any public repository" field):
   enter `qezawat-a/Toobit.Agent` and continue. Altare rebuilds on every push
   and builds the repo `Dockerfile` (`dotnet/sdk:11.0` → `aspnet:11.0`), so no
   .NET option needs to exist in the panel.
2. **Set env vars in the Altare panel** (never in code or a committed file):
   `TELEGRAM_BOT_TOKEN`, `TELEGRAM_ALLOWED_USER_IDS`, `LLM_PROVIDER`,
   `LLM_ENDPOINT`, `LLM_MODEL`, `LLM_API_KEY`, `TOOBIT_API_KEY`,
   `TOOBIT_API_SECRET`, `AUTONOMOUS_ENABLED`, `AUTONOMOUS_WATCH_SYMBOLS`,
   `WEB_PUBLIC_URL` (your public HTTPS app URL), `WEB_TRADING_ENABLED`
   (see `.env.docker.example` for the full list), plus
   `Agent__Mcp__Enabled=false` — MCP stdio is for local desktop clients, not a
   server container. The web host listens on container port $PORT (panel) or
   8080; attach the panel's HTTPS domain to that port.
3. Caveats:
   - **HTTPS is mandatory** for Telegram Mini Apps: `WEB_PUBLIC_URL` must be
     a public `https://` URL reaching this container's port, or the `/chart`
     button will not open inside Telegram.
   - **Persistent data** lives under `/root/.toobit-agent` (owner file, chat
     history, memory, audit log). Attach a persistent volume/disk to that
     path on the panel, otherwise a redeploy starts with empty memory/history
     (the bot itself still works; credentials come from env vars).
   - **Run only one instance.** Two copies polling Telegram get HTTP 409.

**SSH alternative (recommended if Altare gives you SSH):** skip the app
wizard, SSH into the server and run Compose yourself — the
`toobit-data` named volume persists and you control the HTTPS proxy:

```bash
git clone https://github.com/qezawat-a/Toobit.Agent.git
cd Toobit.Agent
cp .env.docker.example .env && nano .env     # fill real values, never commit .env
docker compose up -d --build
docker compose logs -f --tail=100
```

### Android / Termux — not supported natively (proot-distro required)

**Android/Termux is not supported.** There is no supported way to run the
.NET SDK directly in Termux — you must install a Linux distribution with
`proot-distro` (e.g. Rocky Linux or Debian) and build inside it.

Do **not** install .NET directly in Termux. Termux uses Android's Bionic libc,
while the official SDK binaries need glibc (`/lib/ld-linux-aarch64.so.1`), so
they cannot execute there at all:

- Termux's own `dotnet` package is incomplete and fails with
  `Error: [/data/data/com.termux/files/usr/lib/dotnet/host/fxr] does not exist`.
- Running `dotnet-install.sh` in Termux extracts the files, but the binary
  then fails with `bash: .../.dotnet/dotnet: cannot execute: required file not found`.

Run a normal Linux userland with proot-distro instead. From Termux, pick a
distro (Rocky Linux and Debian both work) and log into it:

```bash
pkg install -y proot-distro git curl

proot-distro install rockylinux:10.3.20261112   # or: proot-distro install debian
proot-distro login rockylinux                   # or: proot-distro login debian
```

Inside the distro, install the SDK dependencies — on Rocky Linux:

```bash
dnf install -y curl git ca-certificates glibc krb5-libs libgcc libicu libstdc++ openssl-libs tzdata
```

or on Debian:

```bash
apt update && apt install -y curl git libicu-dev
```

Then, in either distro (it works there because they have glibc), install the
SDK with the official install script, clone the repo, and build:

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh && bash /tmp/dotnet-install.sh --channel 11.0 --install-dir "$HOME/.dotnet"

git clone https://github.com/qezawat-a/Toobit.Agent.git ~/Toobit.Agent
cd ~/Toobit.Agent
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet restore && dotnet build -c Release
```

Notes:

- Each `proot-distro login debian` starts a fresh shell; add the `PATH` export
  from the build command above to `~/.bashrc` so `dotnet` is found
  automatically. The SDK stays installed in the container between sessions.
- The copy cloned on the Termux side (`~/Toobit.Agent` in Termux) is a
  different directory from the one inside the distro (`/root/Toobit.Agent`);
  clone/build inside the distro as shown above.
- The Rocky image reference depends on your proot-distro version: classic
  Termux builds accept `rockylinux:10.3.20261112` (login: `rockylinux`),
  while proot-distro v5 is OCI-based and uses the Docker reference
  `rockylinux/rockylinux:10` (login: `rockylinux`). Run
  `proot-distro search rockylinux` to see what your version accepts.

## Telegram Mini App (live chart)

The same process that runs the bot also serves a Telegram Mini App: the
vendored [OpenTick](https://github.com/qezawat-a/opentick) terminal (MIT,
see `src/Toobit.Agent.Web/wwwroot/OPENTICK-LICENSE.txt`; rebuild it with
`python3 tools/build_miniapp.py <opentick-checkout>`), backed server-side by
`Toobit.Net` through `IExchangeService`. Open it from Telegram with the
bot's `/chart` command (needs `WEB_PUBLIC_URL`).

What works inside:

- **Live data:** BTC/ETH/SOL/XRP USDT-M candles (8 timeframes, 3000-bar
  warm-up), depth-of-market, quotes and 24h change streamed over SSE;
  indicators SMA/EMA/Bollinger/VWAP/RSI/MACD/Stochastic/ATR; replay mode.
- **Real trading (not paper):** market/limit/stop orders, cancel, close
  (full/partial) and TP/SL modify on USDT-M futures, plus spot
  balance/order endpoints (`/api/spot/*`). The paper account engine and
  account reset are disabled for the live account. MARKET futures orders go
  out as LIMIT + `priceType: MARKET`, STOP_LIMIT is rejected (no such
  Toobit order type). Emergency stops: `WEB_TRADING_ENABLED=false` or
  `Agent:Mcp:ReadOnly=true` blocks every write from the UI.
- **Agent-drawn chart:** drawings/alerts are stored server-side per user
  (`drawings.json`/`alerts.json` under the web data dir) and synced live.
  The agent draws with the Kernel `Chart` plugin / MCP tools
  `chart_draw`, `chart_list_drawings`, `chart_delete_drawing`,
  `chart_clear_drawings`, `chart_set_view` — e.g. *"draw a horizontal line
  at 50000 on BTC and switch my chart to it"*. Drawing types mirror the UI:
  trend, ray, ext, hline, vline, rect, fib, long, short, text.
- **Auth:** the page posts Telegram `initData` to `/api/auth/telegram`;
  the server verifies the official HMAC signature, `auth_date` freshness
  and the Telegram allow-list, then issues a 12h session token used for API
  and SSE calls. Toobit/LLM credentials never reach the browser. When no
  bot token/allow-list is configured (or `WEB_REQUIRE_TELEGRAM_AUTH=false`)
  the API runs in local-dev mode as user 0 — never use that publicly.

Config (env): `WEB_ENABLED=true`, `WEB_PORT=8080` (or panel `$PORT`),
`WEB_PUBLIC_URL=https://…`, `WEB_TRADING_ENABLED=true`,
`WEB_REQUIRE_TELEGRAM_AUTH` (unset = auto), `WEB_DATA_DIR` (optional).

## Run the MCP server

The host reads `appsettings.json` from its output directory, so it can be launched from anywhere:

```bash
dotnet run --project src/Toobit.Agent.Host
```

Logs are written to **stderr** so stdout stays a clean MCP stdio channel.

## Talk to the agent (Telegram / CLI)

The agent can chat with you interactively using the same LLM, Trading plugin,
system prompt and long-term memory as the autonomous loop.

### Telegram bot

Create a bot with @BotFather and set its token:

```bash
export Agent__Telegram__BotToken=123456:ABC...
# Optional allow-list (comma-separated Telegram user IDs). If empty, the first
# person who messages the bot becomes its permanent owner.
export Agent__Telegram__AllowedUserIds=123456789
```

Start the bot (the default host also starts the autonomous loop and MCP stdio):

```bash
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_HOME="$HOME" && dotnet src/Toobit.Agent.Host/bin/Release/net11.0/Toobit.Agent.Host.dll
```

Prefer the classic names in container dashboards (Railway, Enzo, and similar
panels) where double-underscore `Agent__*` names are awkward or do not work —
they are accepted as fallbacks for the Telegram settings:

```bash
export TELEGRAM_BOT_TOKEN=123456:ABC...
export TELEGRAM_ALLOWED_USER_IDS=123456789
# Optional:
export TELEGRAM_API_URL=https://api.telegram.org
export TELEGRAM_PROXY=http://host:port
```

If both forms are set, `Agent__*` takes precedence. If Telegram is filtered on
your network, set `TELEGRAM_PROXY` (or `Agent__Telegram__Proxy`) or a Bot API
mirror in `Agent__Telegram__ApiUrl`.

Bot commands: `/help`, `/status` (spot/futures balances + open positions),
`/chart` (open the live-trading Mini App, needs `WEB_PUBLIC_URL`),
`/reset` (clear conversation), `/id` (show your Telegram user ID).
Conversations are stored per chat under `~/.toobit-agent/chats`.
The bot only answers private chats from authorized users.

### Local CLI chat

```bash
dotnet run --project src/Toobit.Agent.Host -- --cli
```

Type messages directly in the terminal. Use `/reset` to clear the
conversation and `/exit` (or Ctrl-D) to quit. CLI mode does not start the MCP
stdio server or the background channels.

### Claude Desktop / Cursor MCP configuration

```json
{
  "mcpServers": {
    "toobit-agent": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "/absolute/path/to/Toobit.Agent/src/Toobit.Agent.Host"
      ],
      "env": {
        "Agent__Toobit__ApiKey": "YOUR_API_KEY",
        "Agent__Toobit__ApiSecret": "YOUR_API_SECRET",
        "Agent__Mcp__ReadOnly": "false"
      }
    }
  }
}
```

For production, publish first and point the client at the built DLL instead of `dotnet run`.

### Read-only mode

Set `Agent:Mcp:ReadOnly` to `true` (or `Agent__Mcp__ReadOnly=true`) to disable every write tool: spot/futures order placement, cancellation, leverage, margin, withdrawals and transfers. Public market tools and account queries remain available.

## Configuration

All settings are under the `Agent` section in `src/Toobit.Agent.Host/appsettings.json`.

| Section | Key | Description |
|---|---|---|
| `Toobit` | `ApiKey` / `ApiSecret` | Toobit credentials |
| `Toobit` | `BaseUrl` | Optional custom REST base URL |
| `Toobit` | `SocketUrl` | Optional custom WebSocket URL (defaults to the official `wss://stream.toobit.com`) |
| `Llm` | `Provider` | `openai`, `azure`, `ollama`, `custom` |
| `Llm` | `Model` / `ApiKey` / `Endpoint` | LLM connection. `custom` and `ollama` use any OpenAI-compatible `Endpoint`; `openai` also accepts an `Endpoint` override |
| `Llm` | `Organization` | Optional OpenAI organization/project id |
| `Llm` | `Temperature` | Sampling temperature (default `0.2`) |
| `Llm` | `MaxTokens` | Max response tokens (default `4096`) |
| `Autonomous` | `Enabled` | Enable the background decision loop |
| `Autonomous` | `IntervalSeconds` | Seconds between decision cycles (default `30`) |
| `Autonomous` | `WatchSymbols` | Spot or USDT-M futures symbols to monitor |
| `Autonomous` | `SystemPrompt` | Strategy instructions |
| `Mcp` | `Enabled` | Enable the MCP stdio server |
| `Mcp` | `ReadOnly` | Disable all write tools |
| `Mcp` | `ServerName` / `ServerVersion` | Name/version reported to MCP clients |
| `Chat` | `MaxHistoryMessages` | Previous messages kept per conversation (default 20) |
| `Telegram` | `Enabled` / `BotToken` | Enable the Telegram bot and set the @BotFather token |
| `Telegram` | `AllowedUserIds` | Comma-separated allowed Telegram user IDs (empty = first user becomes owner) |
| `Telegram` | `ApiUrl` / `Proxy` | Optional Bot API mirror / HTTP(S) proxy |
| `Telegram` | `PollTimeoutSeconds` | Long-polling timeout, 0-50 (default 30) |
| `Web` | `Enabled` / `Port` | Mini App web host on/off and bind port (default 8080; panel `$PORT` wins) |
| `Web` | `PublicUrl` | Public HTTPS Mini App URL shown by the bot's `/chart` button (`WEB_PUBLIC_URL`) |
| `Web` | `TradingEnabled` | Master switch for order placement from the Mini App (default true) |
| `Web` | `RequireTelegramAuth` | Force initData auth; empty = auto (on when bot token + allow-list set) |
| `Web` | `DataDir` | Drawings/alerts directory (default `~/.toobit-agent/web`) |
| `Web` | `MaxAuthAgeSeconds` | Max accepted initData `auth_date` age (default 300) |

Prefer environment variables for credentials:

```bash
export Agent__Toobit__ApiKey=...
export Agent__Toobit__ApiSecret=...
```

## Agent skills

The official Toobit skills are copied verbatim:

```text
skills/
├── LICENSE
├── README.md
├── toobit-cex-market/SKILL.md
├── toobit-cex-portfolio/SKILL.md
└── toobit-cex-trade/SKILL.md
```

They describe the companion `toobit` CLI, which is published separately:

```bash
npm install -g toobit-trade-cli
```

The MCP server in this repository exposes the same official tool names, so an MCP client can use the skills' tool references directly.

## Project structure

```text
Toobit.Agent/
├── src/
│   ├── Toobit.Agent.Core/        # Options, IExchangeService, enum/symbol helpers
│   ├── Toobit.Agent.Exchange/    # Toobit.Net 4.11.0 adapter
│   ├── Toobit.Agent.Mcp/         # Official-name MCP tools
│   ├── Toobit.Agent.Brain/       # Semantic Kernel plugin + autonomous loop + chart plugin
│   ├── Toobit.Agent.Web/         # Mini App Kestrel host: API/SSE, Toobit bridge, vendored OpenTick UI
│   └── Toobit.Agent.Host/        # Composition root / stdio MCP host
├── tools/build_miniapp.py        # Rebuild wwwroot/index.html from an OpenTick checkout
├── skills/                       # Official Toobit agent skills
├── .claude/skills/toobit-net/    # Official Toobit.Net C# skill
├── Dockerfile                    # Multi-stage .NET 11 image (no secrets baked in)
├── docker-compose.yml            # Server deploy: env_file + named volume toobit-data
├── .env.docker.example           # Env template — copy to untracked .env on the server
└── Toobit.Agent.sln
```

## Security notes

- Never commit API keys or secrets; use environment variables or a local untracked `appsettings.Development.json`.
- Use `Agent:Mcp:ReadOnly=true` when you only need market data or portfolio inspection.
- Test with small amounts or a sub-account before enabling the autonomous loop.
- Mini App: keep Telegram auth on (token + allow-list) in any public deploy;
  `WEB_REQUIRE_TELEGRAM_AUTH=false` is for local development only. Use
  `WEB_TRADING_ENABLED=false` as the UI kill-switch when you only want charts.

## References

- [Toobit.Net](https://github.com/JKorf/Toobit.Net)
- [Toobit agent skills](https://github.com/toobit-docs/agent-skills)
- [Toobit MCP documentation](https://api-docs.toobit.com/agent/mcp-server.html)
- [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk)

---

**Disclaimer:** trading involves risk. This project is not financial advice. Use at your own risk.
