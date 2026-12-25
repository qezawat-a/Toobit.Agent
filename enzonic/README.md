# Toobit Telegram Bot (Enzonic Deploy)

A **Telegram webhook bot** for Toobit market data with **real-time WebSocket streaming**, designed to run on [Enzonic Deploy](https://deploy.enzonic.com) (Node.js server mode).

## Features

- `/price <symbol>` — 24-hour ticker (uses WebSocket cache if available)
- `/live` — real-time prices from WebSocket stream
- `/chart <symbol> [interval]` — kline summary (1m, 5m, 15m, 1h, 4h, 1d, 1w)
- `/depth <symbol>` — top 5 order book levels
- `/trades <symbol>` — recent trades
- `/funding <symbol>` — current funding rate (futures)
- `/clear` — clear conversation history
- **Free-form chat** — ask anything; the bot fetches live data and answers via LLM
- **WebSocket streaming** — real-time price updates for configured symbols

## Environment Variables

| Variable                       | Required | Default                        | Description                                           |
| ------------------------------ | -------- | ------------------------------ | ----------------------------------------------------- |
| `TELEGRAM_BOT_TOKEN`           | ✅       |                                | Bot token from @BotFather                             |
| `TELEGRAM_ALLOWED_USER_IDS`    |          |                                | Comma-separated Telegram user IDs (empty = allow all) |
| `TELEGRAM_API_URL`             |          | `https://api.telegram.org`     | Bot API mirror                                        |
| `TELEGRAM_SECRET`              |          |                                | Random string appended to webhook path for security   |
| `LLM_PROVIDER`                 |          | `custom`                       | `openai`, `azure`, `ollama`, `custom`                 |
| `LLM_MODEL`                    |          | `gpt-4o`                       | Model name                                            |
| `LLM_API_KEY`                  |          |                                | API key for the LLM provider                          |
| `LLM_ENDPOINT`                 |          |                                | OpenAI-compatible `/v1/chat/completions` URL          |
| `LLM_TEMPERATURE`              |          | `0.8`                          | Sampling temperature                                  |
| `LLM_MAX_TOKENS`               |          | `32768`                        | Max response tokens                                   |
| `LLM_ORGANIZATION`             |          |                                | OpenAI organization/project id                        |
| `TOOBIT_API_KEY`               |          |                                | Toobit API key (for authenticated endpoints)          |
| `TOOBIT_API_SECRET`            |          |                                | Toobit API secret                                     |
| `TOOBIT_BASE_URL`              |          | `https://api.toobit.com`       | REST base URL                                         |
| `TOOBIT_SOCKET_URL`            |          | `wss://stream.toobit.com`      | WebSocket URL                                         |
| `AUTONOMOUS_ENABLED`           |          | `false`                        | (reserved for future use)                             |
| `AUTONOMOUS_INTERVAL_SECONDS`  |          | `30`                           | (reserved for future use)                             |
| `AUTONOMOUS_WATCH_SYMBOLS`     |          | `BTC-SWAP-USDT,ETH-SWAP-USDT`  | Comma-separated symbols to stream via WebSocket       |
| `CHAT_MAX_HISTORY_MESSAGES`    |          | `50`                           | Conversation history depth per user                   |
| `PORT`                         |          | `3000`                         | Assigned by Enzonic automatically                     |

## Deploying to Enzonic

1. Import this repo in [Enzonic Deploy](https://deploy.enzonic.com).
2. Set **Root Directory** to `enzonic`.
3. Add the env vars above in the project settings.
4. After deploy, copy the deployment URL (`https://<project>.enzonic.cloud`).
5. Register the webhook with Telegram:

```bash
curl "https://api.telegram.org/bot<TOKEN>/setWebhook?url=https://<project>.enzonic.cloud/webhook/<SECRET>"
```

Replace `<TOKEN>` with your bot token and `<SECRET>` with the value you set in `TELEGRAM_SECRET` (or omit `/<SECRET>` if you left it empty).

## WebSocket Streaming

The bot connects to Toobit's WebSocket API (`wss://stream.toobit.com`) and subscribes to ticker updates for all symbols in `AUTONOMOUS_WATCH_SYMBOLS`. This provides:

- **Real-time prices** via `/live` command
- **Faster `/price` responses** (uses cached data when available)
- **Live context for LLM** — the AI sees current prices when answering questions

The WebSocket reconnects automatically if disconnected.

## Health Endpoints

- `GET /` — simple "running" message
- `GET /health` — JSON status (WebSocket connected, streaming symbols, price count)
- `GET /status` — debug info (prices, conversation count)

## Local Development

```bash
cd enzonic
npm install
export TELEGRAM_BOT_TOKEN=...
export LLM_ENDPOINT=https://api.flyrouter.ai/v1/chat/completions
export LLM_API_KEY=...
export AUTONOMOUS_WATCH_SYMBOLS=BTC-SWAP-USDT,ETH-SWAP-USDT
npm run dev
```

Then use [ngrok](https://ngrok.com) to expose the local server and register the ngrok URL as the webhook.

## License

MIT
