# Toobit Telegram Market Bot (Enzonic)

A separate Node.js/Express Telegram webhook app for **public Toobit market data**. This is not the .NET trading agent; see the repository's [main README](../README.md) for the .NET host and its tools.

## What this bot does

- `/price [symbol]` — 24-hour ticker from the WebSocket cache when available; otherwise REST.
- `/live` — display the latest cached ticker messages.
- `/chart [symbol] [interval]` — summarize recent candles fetched by REST. The interval is passed to Toobit; the bot does not validate it.
- `/depth [symbol]` — display up to five REST order-book levels on each side.
- `/trades [symbol]` — display recent public trades from REST.
- `/funding [symbol]` — fetch a public futures funding rate from REST.
- `/clear` — clear this process's in-memory LLM conversation history for the user.
- Free-form text — send a chat-completions request to the configured LLM; public market data is added when the code recognizes a symbol.

### Important: no trading or position management

This Node.js app is **market-data only**. It has no order-placement, order-cancellation, account/position query, TP/SL, trailing-stop, or position-management commands. `TOOBIT_API_KEY` and `TOOBIT_API_SECRET` are not used by this app; do not add trading credentials expecting them to enable trading.

The WebSocket code starts with the Express server and requests public ticker streams for `AUTONOMOUS_WATCH_SYMBOLS`. Those messages are used only for `/live`, a cached `/price` response, and LLM context. The socket does not execute trades or manage positions. A connected socket is not proof that ticker messages are being parsed; check both the `websocket` and `prices` fields from `/health`.

The separate .NET host has its own trading tools, including futures order operations and `futures_set_trading_stop` for TP/SL, and its own private user-data stream subscriptions when the autonomous service is enabled. Its stream callbacks currently log updates; they are not an event-driven trailing-stop or position-management engine. Those capabilities are **not part of this Node app**. No trailing-stop operation was found in the repository.

## Environment variables used by this Node app

Set these in the Enzonic project's environment settings or in a local `.env` file. The Node app reads classic names such as `TELEGRAM_BOT_TOKEN`; it does **not** read the .NET `Agent__...` configuration names.

| Variable | Required | Default | Actual behavior |
|---|---:|---|---|
| `TELEGRAM_BOT_TOKEN` | Yes | — | Telegram bot token. The app exits at startup if missing. |
| `TELEGRAM_ALLOWED_USER_IDS` | No | empty | Comma-separated Telegram user IDs. Empty allows every user; set an allow-list for a private bot. |
| `TELEGRAM_API_URL` | No | `https://api.telegram.org` | Telegram Bot API base URL. |
| `TELEGRAM_SECRET` | No | empty | Added as a URL path segment: `/webhook/<value>`. It is not checked as Telegram's `secret_token` header. |
| `LLM_PROVIDER` | No | `custom` | Logged as a label only; it does not select or configure a provider. Requests are always sent as OpenAI-compatible chat completions. |
| `LLM_MODEL` | No | `gpt-4o` | Model field sent to the configured endpoint. |
| `LLM_API_KEY` | Needed for free-form chat | empty | Sent as a Bearer token to the LLM endpoint. |
| `LLM_ENDPOINT` | Needed for free-form chat | empty | **Complete** chat-completions URL, e.g. `https://example.com/v1/chat/completions`. The app does not append a path. |
| `LLM_TEMPERATURE` | No | `0.8` | Sampling temperature sent in the request. |
| `LLM_MAX_TOKENS` | No | `32768` | `max_tokens` sent in the request; the provider may enforce a lower limit or reject it. |
| `LLM_ORGANIZATION` | No | empty | Optional `OpenAI-Organization` request header. |
| `TOOBIT_BASE_URL` | No | `https://api.toobit.com` | Base URL for the public REST requests. |
| `TOOBIT_SOCKET_URL` | No | `wss://stream.toobit.com` | Base URL used to construct the public ticker WebSocket URL. |
| `TOOBIT_API_KEY` | No | empty | Currently unused. Public market commands do not require it. |
| `TOOBIT_API_SECRET` | No | empty | Currently unused. Public market commands do not require it. |
| `AUTONOMOUS_WATCH_SYMBOLS` | No | `BTC-SWAP-USDT,ETH-SWAP-USDT` | Comma-separated symbols used for ticker WebSocket streams. Set empty to skip connecting. |
| `AUTONOMOUS_ENABLED` | No | `false` | Reserved; no autonomous trading loop is implemented in this app. Does not enable/disable its ticker WebSocket. |
| `AUTONOMOUS_INTERVAL_SECONDS` | No | `30` | Reserved; currently unused. |
| `CHAT_MAX_HISTORY_MESSAGES` | No | `50` | Maximum in-memory message entries retained per user. History is lost when the process restarts. |
| `PORT` | No | `3000` | HTTP port; Enzonic normally provides this. |

`MCP_ENABLED`, `MCP_READ_ONLY`, and the other `Agent__...` settings belong to the separate .NET app and are not implemented here.

## Deploy to Enzonic

1. Import the repository in Enzonic Deploy.
2. Set the project **Root Directory** to `enzonic`.
3. Set the environment variables above. For private access, configure `TELEGRAM_ALLOWED_USER_IDS` with your Telegram numeric user ID.
4. Deploy and use the exact HTTPS URL shown by Enzonic (the imported project previously showed `https://toobit-bot.enzonic.dev`; confirm it is active in the dashboard).
5. Register the webhook. Run this in Bash after exporting the values locally:

```bash
export TELEGRAM_BOT_TOKEN='...'
export DEPLOY_URL='https://your-project.enzonic.dev'
export TELEGRAM_SECRET='...' # use the same value configured in Enzonic; may be empty

WEBHOOK_PATH='/webhook'
if [ -n "$TELEGRAM_SECRET" ]; then
  WEBHOOK_PATH="$WEBHOOK_PATH/$TELEGRAM_SECRET"
fi
curl --fail-with-body --silent --show-error --get \
  "https://api.telegram.org/bot${TELEGRAM_BOT_TOKEN}/setWebhook" \
  --data-urlencode "url=${DEPLOY_URL}${WEBHOOK_PATH}"
```

Check the deployed app's `GET /health` endpoint and Telegram's `getWebhookInfo` response. The current webhook route uses a secret URL path only; it does not validate Telegram's webhook secret-token header. Treat the URL as sensitive and restrict allowed Telegram user IDs.

## WebSocket and health checks

The app starts the ticker socket when the Express server starts, as long as `AUTONOMOUS_WATCH_SYMBOLS` is not empty. It constructs a combined ticker URL using the configured socket base and symbol stream names. Confirm behavior against the current Toobit WebSocket documentation and the deployed `/health` output before relying on live data; the code's `websocket: true` means only that the socket is open.

- `GET /` — process-running text response.
- `GET /health` — process status, socket-open flag, configured symbols, and number of cached prices.
- `GET /status` — debug data, including cached prices and conversation count. Avoid exposing this endpoint publicly if those details are sensitive.

## Local development

Create an untracked `enzonic/.env` file (it is ignored by Git):

```dotenv
TELEGRAM_BOT_TOKEN=
TELEGRAM_ALLOWED_USER_IDS=
TELEGRAM_API_URL=https://api.telegram.org
TELEGRAM_SECRET=
LLM_PROVIDER=custom
LLM_MODEL=gpt-4o
LLM_API_KEY=
LLM_ENDPOINT=https://example.com/v1/chat/completions
LLM_TEMPERATURE=0.8
LLM_MAX_TOKENS=32768
LLM_ORGANIZATION=
TOOBIT_BASE_URL=https://api.toobit.com
TOOBIT_SOCKET_URL=wss://stream.toobit.com
TOOBIT_API_KEY=
TOOBIT_API_SECRET=
AUTONOMOUS_WATCH_SYMBOLS=BTC-SWAP-USDT,ETH-SWAP-USDT
AUTONOMOUS_ENABLED=false
AUTONOMOUS_INTERVAL_SECONDS=30
CHAT_MAX_HISTORY_MESSAGES=50
PORT=3000
```

The app does not load `.env` automatically. With Bash, load it and start the server:

```bash
cd enzonic
npm install
set -a
. ./.env
set +a
npm start
```

Expose the local HTTP server through a secure tunnel to test Telegram webhooks. Never commit `.env` or paste tokens into source control.

## License

MIT
