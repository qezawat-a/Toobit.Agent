/**
 * Toobit Telegram Webhook Bot
 * Runs on Enzonic Deploy (Express server mode).
 * Includes WebSocket streaming for real-time price alerts.
 *
 * ENV (all from your .NET agent config):
 *   TELEGRAM_BOT_TOKEN        – from @BotFather
 *   TELEGRAM_ALLOWED_USER_IDS – comma-separated Telegram user IDs (empty = allow all)
 *   TELEGRAM_API_URL          – Bot API mirror (default: https://api.telegram.org)
 *   TELEGRAM_SECRET           – random string appended to webhook path
 *   LLM_PROVIDER              – openai | azure | ollama | custom
 *   LLM_MODEL                 – model name
 *   LLM_API_KEY               – API key
 *   LLM_ENDPOINT              – OpenAI-compatible base URL
 *   LLM_TEMPERATURE           – sampling temperature (default: 0.8)
 *   LLM_MAX_TOKENS            – max response tokens (default: 32768)
 *   LLM_ORGANIZATION          – OpenAI org id (optional)
 *   TOOBIT_API_KEY            – Toobit API key (for authenticated endpoints)
 *   TOOBIT_API_SECRET         – Toobit API secret
 *   TOOBIT_BASE_URL           – REST base (default: https://api.toobit.com)
 *   TOOBIT_SOCKET_URL         – WebSocket (default: wss://stream.toobit.com)
 *   AUTONOMOUS_ENABLED        – enable background loop (not used in webhook bot)
 *   AUTONOMOUS_INTERVAL_SECONDS
 *   AUTONOMOUS_WATCH_SYMBOLS  – comma-separated symbols to stream
 *   CHAT_MAX_HISTORY_MESSAGES – conversation history depth
 *   MCP_ENABLED / MCP_READ_ONLY – not applicable here
 *   PORT                      – assigned by Enzonic
 */

import express from "express";
import { WebSocket } from "ws";

// ─────────────────────────────────────────────────────────────────────────────
// Environment
// ─────────────────────────────────────────────────────────────────────────────

const {
  // Telegram
  TELEGRAM_BOT_TOKEN,
  TELEGRAM_ALLOWED_USER_IDS = "",
  TELEGRAM_API_URL = "https://api.telegram.org",
  TELEGRAM_SECRET = "",
  // LLM
  LLM_PROVIDER = "custom",
  LLM_MODEL = "gpt-4o",
  LLM_API_KEY = "",
  LLM_ENDPOINT = "",
  LLM_TEMPERATURE = "0.8",
  LLM_MAX_TOKENS = "32768",
  LLM_ORGANIZATION = "",
  // Toobit
  TOOBIT_API_KEY = "",
  TOOBIT_API_SECRET = "",
  TOOBIT_BASE_URL = "https://api.toobit.com",
  TOOBIT_SOCKET_URL = "wss://stream.toobit.com",
  // Autonomous / watch
  AUTONOMOUS_ENABLED = "false",
  AUTONOMOUS_INTERVAL_SECONDS = "30",
  AUTONOMOUS_WATCH_SYMBOLS = "BTC-SWAP-USDT,ETH-SWAP-USDT",
  // Chat
  CHAT_MAX_HISTORY_MESSAGES = "50",
  // Server
  PORT = "3000",
} = process.env;

if (!TELEGRAM_BOT_TOKEN) throw new Error("TELEGRAM_BOT_TOKEN is required");

const allowedUsers = new Set(
  TELEGRAM_ALLOWED_USER_IDS.split(",").map((s) => s.trim()).filter(Boolean)
);
const telegramApi = `${TELEGRAM_API_URL}/bot${TELEGRAM_BOT_TOKEN}`;
const watchSymbols = AUTONOMOUS_WATCH_SYMBOLS.split(",").map((s) => s.trim()).filter(Boolean);
const maxHistory = parseInt(CHAT_MAX_HISTORY_MESSAGES, 10) || 50;

// Per-user conversation history
const conversationHistory = new Map();

// ─────────────────────────────────────────────────────────────────────────────
// Toobit REST helpers
// ─────────────────────────────────────────────────────────────────────────────

async function toobitGet(path, params = {}) {
  const url = new URL(path, TOOBIT_BASE_URL);
  for (const [k, v] of Object.entries(params)) {
    if (v != null) url.searchParams.set(k, String(v));
  }
  const res = await fetch(url);
  if (!res.ok) throw new Error(`Toobit ${res.status}: ${await res.text()}`);
  return res.json();
}

async function getTicker(symbol) {
  return toobitGet("/quote/v1/ticker/24hr", { symbol });
}

async function getKlines(symbol, interval = "1h", limit = 50) {
  return toobitGet("/quote/v1/klines", { symbol, interval, limit });
}

async function getDepth(symbol, limit = 20) {
  return toobitGet("/quote/v1/depth", { symbol, limit });
}

async function getTrades(symbol, limit = 50) {
  return toobitGet("/quote/v1/trades", { symbol, limit });
}

async function getFundingRate(symbol) {
  return toobitGet("/api/v1/futures/fundingRate", { symbol });
}

async function getBookTicker(symbol) {
  return toobitGet("/quote/v1/ticker/bookTicker", { symbol });
}

async function getPriceTicker(symbol) {
  return toobitGet("/quote/v1/ticker/price", { symbol });
}

// ─────────────────────────────────────────────────────────────────────────────
// Toobit WebSocket — real-time price streaming
// ─────────────────────────────────────────────────────────────────────────────

const latestPrices = new Map(); // symbol -> { price, time }
let ws = null;
let wsReconnectTimer = null;

function connectWebSocket() {
  if (ws) return;
  if (!watchSymbols.length) return;

  const streams = watchSymbols.map((s) => `${s.toLowerCase()}@ticker`).join("/");
  const wsUrl = `${TOOBIT_SOCKET_URL}/stream?streams=${streams}`;

  console.log("WebSocket connecting:", wsUrl);
  ws = new WebSocket(wsUrl);

  ws.on("open", () => {
    console.log("WebSocket connected, streaming:", watchSymbols.join(", "));
  });

  ws.on("message", (raw) => {
    try {
      const msg = JSON.parse(raw.toString());
      // Combined stream format: { stream: "btc-swap-usdt@ticker", data: {...} }
      const data = msg.data || msg;
      const symbol = (data.s || data.symbol || "").toUpperCase();
      if (symbol) {
        latestPrices.set(symbol, {
          price: data.c || data.lastPrice || data.p,
          high: data.h || data.highPrice,
          low: data.l || data.lowPrice,
          volume: data.v || data.volume,
          change: data.P || data.priceChangePercent,
          time: Date.now(),
        });
      }
    } catch {}
  });

  ws.on("close", () => {
    console.log("WebSocket closed, reconnecting in 5s...");
    ws = null;
    wsReconnectTimer = setTimeout(connectWebSocket, 5000);
  });

  ws.on("error", (err) => {
    console.error("WebSocket error:", err.message);
    ws?.close();
  });
}

// ─────────────────────────────────────────────────────────────────────────────
// LLM helper (OpenAI-compatible)
// ─────────────────────────────────────────────────────────────────────────────

const SYSTEM_PROMPT = `You are a Toobit trading assistant with real-time access to the Toobit exchange.
You can see live prices, charts, order books, funding rates, and recent trades.
When market data is provided in the conversation, use it to answer accurately.
Keep answers concise — Telegram messages have a 4096 character limit.
Format numbers with commas and 2-6 decimals as appropriate. Use emoji sparingly.
If the user asks about trading strategies, risk management, or technical analysis, provide helpful guidance.`;

async function chat(userId, userMessage, marketContext = "") {
  if (!LLM_ENDPOINT || !LLM_API_KEY) {
    return "⚠️ LLM not configured. Set LLM_ENDPOINT and LLM_API_KEY.";
  }

  // Get or create conversation history
  if (!conversationHistory.has(userId)) {
    conversationHistory.set(userId, []);
  }
  const history = conversationHistory.get(userId);

  // Build user content with market context
  const content = marketContext
    ? `[Live Market Data]\n${marketContext}\n\n[User]\n${userMessage}`
    : userMessage;

  // Add to history
  history.push({ role: "user", content });

  // Trim history to max
  while (history.length > maxHistory) {
    history.shift();
  }

  // Build messages array
  const messages = [{ role: "system", content: SYSTEM_PROMPT }, ...history];

  try {
    const headers = {
      "Content-Type": "application/json",
      Authorization: `Bearer ${LLM_API_KEY}`,
    };
    if (LLM_ORGANIZATION) {
      headers["OpenAI-Organization"] = LLM_ORGANIZATION;
    }

    const res = await fetch(LLM_ENDPOINT, {
      method: "POST",
      headers,
      body: JSON.stringify({
        model: LLM_MODEL,
        messages,
        max_tokens: parseInt(LLM_MAX_TOKENS, 10),
        temperature: parseFloat(LLM_TEMPERATURE),
      }),
    });

    if (!res.ok) {
      const errText = await res.text();
      throw new Error(`LLM ${res.status}: ${errText.slice(0, 200)}`);
    }

    const data = await res.json();
    const reply = data.choices?.[0]?.message?.content || "⚠️ Empty LLM response";

    // Add assistant reply to history
    history.push({ role: "assistant", content: reply });

    return reply;
  } catch (err) {
    console.error("LLM error:", err);
    return `⚠️ LLM error: ${err.message}`;
  }
}

// ─────────────────────────────────────────────────────────────────────────────
// Telegram helpers
// ─────────────────────────────────────────────────────────────────────────────

async function sendMessage(chatId, text, parseMode = "Markdown") {
  // Escape markdown issues and truncate
  const safeText = text.slice(0, 4096);
  const res = await fetch(`${telegramApi}/sendMessage`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      chat_id: chatId,
      text: safeText,
      parse_mode: parseMode,
    }),
  });
  if (!res.ok) {
    // Retry without parse mode if markdown fails
    if (parseMode) {
      return sendMessage(chatId, text, null);
    }
    console.error("sendMessage failed:", await res.text());
  }
}

async function sendTyping(chatId) {
  await fetch(`${telegramApi}/sendChatAction`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ chat_id: chatId, action: "typing" }),
  }).catch(() => {});
}

// ─────────────────────────────────────────────────────────────────────────────
// Command handlers
// ─────────────────────────────────────────────────────────────────────────────

function formatNumber(n, decimals = 2) {
  const num = parseFloat(n);
  if (isNaN(num)) return n;
  return num.toLocaleString("en-US", {
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  });
}

const COMMANDS = {
  "/start": async (chatId) => {
    const symbols = watchSymbols.length ? watchSymbols.join(", ") : "none configured";
    await sendMessage(
      chatId,
      `👋 *Toobit Market Bot*\n\n` +
        `*Commands:*\n` +
        `/price <symbol>` + ` — 24h ticker\n` +
        `/live` + ` — real-time prices (WebSocket)\n` +
        `/chart <symbol> [interval]` + ` — klines summary\n` +
        `/depth <symbol>` + ` — order book\n` +
        `/trades <symbol>` + ` — recent trades\n` +
        `/funding <symbol>` + ` — funding rate\n` +
        `/clear` + ` — clear chat history\n\n` +
        `*Streaming:* ${symbols}\n\n` +
        `Or just ask me anything about the market!`
    );
  },

  "/help": async (chatId) => COMMANDS["/start"](chatId),

  "/live": async (chatId) => {
    if (!latestPrices.size) {
      return sendMessage(chatId, "📡 No live data yet. WebSocket may be connecting...");
    }
    let reply = "📡 *Live Prices* (WebSocket)\n\n";
    for (const [sym, data] of latestPrices) {
      const age = Math.round((Date.now() - data.time) / 1000);
      const trend = parseFloat(data.change) >= 0 ? "📈" : "📉";
      reply += `${trend} *${sym}*: \`${formatNumber(data.price, 4)}\` (${data.change}%) — ${age}s ago\n`;
    }
    await sendMessage(chatId, reply);
  },

  "/price": async (chatId, args) => {
    const symbol = (args[0] || "BTC-SWAP-USDT").toUpperCase();
    try {
      // Check WebSocket cache first
      if (latestPrices.has(symbol)) {
        const data = latestPrices.get(symbol);
        const age = Math.round((Date.now() - data.time) / 1000);
        const trend = parseFloat(data.change) >= 0 ? "📈" : "📉";
        const reply =
          `${trend} *${symbol}* (live, ${age}s ago)\n\n` +
          `Price: \`${formatNumber(data.price, 4)}\`\n` +
          `High: \`${formatNumber(data.high, 4)}\`  Low: \`${formatNumber(data.low, 4)}\`\n` +
          `Volume: \`${formatNumber(data.volume, 2)}\`\n` +
          `Change: \`${data.change}%\``;
        return sendMessage(chatId, reply);
      }
      // Fall back to REST
      const data = await getTicker(symbol);
      const t = Array.isArray(data) ? data[0] : data;
      if (!t) return sendMessage(chatId, `❌ No data for ${symbol}`);
      const change = t.P || t.priceChangePercent || "0";
      const trend = parseFloat(change) >= 0 ? "📈" : "📉";
      const reply =
        `${trend} *${symbol}* 24h Ticker\n\n` +
        `Price: \`${formatNumber(t.c || t.lastPrice, 4)}\`\n` +
        `High: \`${formatNumber(t.h || t.highPrice, 4)}\`  Low: \`${formatNumber(t.l || t.lowPrice, 4)}\`\n` +
        `Volume: \`${formatNumber(t.v || t.volume, 2)}\`\n` +
        `Change: \`${change}%\``;
      await sendMessage(chatId, reply);
    } catch (err) {
      await sendMessage(chatId, `❌ ${err.message}`);
    }
  },

  "/chart": async (chatId, args) => {
    const symbol = (args[0] || "BTC-SWAP-USDT").toUpperCase();
    const interval = args[1] || "1h";
    try {
      const klines = await getKlines(symbol, interval, 24);
      if (!klines?.length) return sendMessage(chatId, `❌ No klines for ${symbol}`);
      const opens = klines.map((k) => parseFloat(k[1] ?? k.o));
      const closes = klines.map((k) => parseFloat(k[4] ?? k.c));
      const highs = klines.map((k) => parseFloat(k[2] ?? k.h));
      const lows = klines.map((k) => parseFloat(k[3] ?? k.l));
      const volumes = klines.map((k) => parseFloat(k[5] ?? k.v));
      const high = Math.max(...highs);
      const low = Math.min(...lows);
      const totalVol = volumes.reduce((a, b) => a + b, 0);
      const change = (((closes.at(-1) - opens[0]) / opens[0]) * 100).toFixed(2);
      const trend = parseFloat(change) >= 0 ? "📈" : "📉";
      const reply =
        `${trend} *${symbol}* ${interval} (last 24 candles)\n\n` +
        `Open: \`${formatNumber(opens[0], 4)}\`\n` +
        `Close: \`${formatNumber(closes.at(-1), 4)}\`\n` +
        `High: \`${formatNumber(high, 4)}\`  Low: \`${formatNumber(low, 4)}\`\n` +
        `Volume: \`${formatNumber(totalVol, 2)}\`\n` +
        `Change: \`${change}%\``;
      await sendMessage(chatId, reply);
    } catch (err) {
      await sendMessage(chatId, `❌ ${err.message}`);
    }
  },

  "/depth": async (chatId, args) => {
    const symbol = (args[0] || "BTC-SWAP-USDT").toUpperCase();
    try {
      const data = await getDepth(symbol, 5);
      const bids = (data.bids || data.b || []).slice(0, 5);
      const asks = (data.asks || data.a || []).slice(0, 5);
      let reply = `📕 *${symbol}* Order Book\n\n*Asks (sells)*\n`;
      for (const [p, q] of [...asks].reverse()) {
        reply += `\`${formatNumber(p, 4)}\` — ${formatNumber(q, 4)}\n`;
      }
      reply += `\n*Bids (buys)*\n`;
      for (const [p, q] of bids) {
        reply += `\`${formatNumber(p, 4)}\` — ${formatNumber(q, 4)}\n`;
      }
      await sendMessage(chatId, reply);
    } catch (err) {
      await sendMessage(chatId, `❌ ${err.message}`);
    }
  },

  "/trades": async (chatId, args) => {
    const symbol = (args[0] || "BTC-SWAP-USDT").toUpperCase();
    try {
      const trades = await getTrades(symbol, 10);
      if (!trades?.length) return sendMessage(chatId, `❌ No trades for ${symbol}`);
      let reply = `🔄 *${symbol}* Recent Trades\n\n`;
      for (const t of trades.slice(0, 10)) {
        const price = t.p || t.price;
        const qty = t.q || t.qty || t.quantity;
        const side = t.m || t.isBuyerMaker ? "🔴 Sell" : "🟢 Buy";
        reply += `${side}: \`${formatNumber(price, 4)}\` × ${formatNumber(qty, 4)}\n`;
      }
      await sendMessage(chatId, reply);
    } catch (err) {
      await sendMessage(chatId, `❌ ${err.message}`);
    }
  },

  "/funding": async (chatId, args) => {
    const symbol = (args[0] || "BTC-SWAP-USDT").toUpperCase();
    try {
      const data = await getFundingRate(symbol);
      const rate = data.fundingRate ?? data.r ?? data[0]?.fundingRate;
      if (rate == null) return sendMessage(chatId, `❌ No funding data for ${symbol}`);
      const pct = (parseFloat(rate) * 100).toFixed(4);
      const emoji = parseFloat(rate) >= 0 ? "💰" : "💸";
      await sendMessage(chatId, `${emoji} *${symbol}* Funding Rate: \`${pct}%\``);
    } catch (err) {
      await sendMessage(chatId, `❌ ${err.message}`);
    }
  },

  "/clear": async (chatId, _args, userId) => {
    conversationHistory.delete(userId);
    await sendMessage(chatId, "🗑️ Conversation history cleared.");
  },
};

// ─────────────────────────────────────────────────────────────────────────────
// Main handler
// ─────────────────────────────────────────────────────────────────────────────

async function handleUpdate(update) {
  const msg = update.message;
  if (!msg?.text) return;

  const chatId = msg.chat.id;
  const userId = String(msg.from?.id || "");

  // Auth check
  if (allowedUsers.size && !allowedUsers.has(userId)) {
    return sendMessage(chatId, "🚫 You are not authorized.");
  }

  const text = msg.text.trim();

  // Commands
  if (text.startsWith("/")) {
    const [cmd, ...args] = text.split(/\s+/);
    const handler = COMMANDS[cmd.toLowerCase().split("@")[0]];
    if (handler) return handler(chatId, args, userId);
    return sendMessage(chatId, `❓ Unknown command. Try /start`);
  }

  // Show typing indicator
  await sendTyping(chatId);

  // Free-form chat with LLM
  // Fetch relevant market context
  let context = "";

  // Add live prices from WebSocket
  if (latestPrices.size) {
    context += "Live WebSocket prices:\n";
    for (const [sym, data] of latestPrices) {
      context += `${sym}: ${data.price} (${data.change}% 24h)\n`;
    }
    context += "\n";
  }

  // Check if user mentioned a specific symbol
  const symbolMatch = text.match(/\b([A-Z]{2,10}[-_]?(?:SWAP[-_]?)?USDT?)\b/i);
  if (symbolMatch) {
    const sym = symbolMatch[1].toUpperCase().replace("_", "-");
    try {
      const [ticker, klines] = await Promise.all([
        getTicker(sym).catch(() => null),
        getKlines(sym, "1h", 12).catch(() => null),
      ]);
      if (ticker) {
        const t = Array.isArray(ticker) ? ticker[0] : ticker;
        context += `${sym} 24h Ticker: price=${t.c || t.lastPrice}, high=${t.h || t.highPrice}, low=${t.l || t.lowPrice}, volume=${t.v || t.volume}, change=${t.P || t.priceChangePercent}%\n`;
      }
      if (klines?.length) {
        const closes = klines.map((k) => parseFloat(k[4] ?? k.c));
        context += `${sym} last 12 hourly closes: ${closes.map((c) => c.toFixed(2)).join(", ")}\n`;
      }
    } catch {}
  }

  const reply = await chat(userId, text, context);
  await sendMessage(chatId, reply, "Markdown");
}

// ─────────────────────────────────────────────────────────────────────────────
// Express server
// ─────────────────────────────────────────────────────────────────────────────

const app = express();
app.use(express.json());

app.get("/", (_req, res) => res.send("Toobit Telegram Bot is running."));

// Webhook endpoint
const webhookPath = `/webhook${TELEGRAM_SECRET ? "/" + TELEGRAM_SECRET : ""}`;
app.post(webhookPath, async (req, res) => {
  res.sendStatus(200); // ack immediately
  try {
    await handleUpdate(req.body);
  } catch (err) {
    console.error("handleUpdate error:", err);
  }
});

// Health check for Enzonic
app.get("/health", (_req, res) =>
  res.json({
    ok: true,
    websocket: ws?.readyState === WebSocket.OPEN,
    streaming: watchSymbols,
    prices: latestPrices.size,
  })
);

// Debug endpoint (remove in production)
app.get("/status", (_req, res) =>
  res.json({
    websocket: ws?.readyState === WebSocket.OPEN ? "connected" : "disconnected",
    symbols: watchSymbols,
    prices: Object.fromEntries(latestPrices),
    conversations: conversationHistory.size,
  })
);

app.listen(PORT, () => {
  console.log(`Listening on port ${PORT}`);
  console.log(`Webhook path: ${webhookPath}`);
  console.log(`LLM: ${LLM_PROVIDER} / ${LLM_MODEL} @ ${LLM_ENDPOINT}`);
  console.log(`Temperature: ${LLM_TEMPERATURE}, MaxTokens: ${LLM_MAX_TOKENS}`);
  console.log(`Watch symbols: ${watchSymbols.join(", ") || "none"}`);

  // Connect WebSocket
  connectWebSocket();
});
