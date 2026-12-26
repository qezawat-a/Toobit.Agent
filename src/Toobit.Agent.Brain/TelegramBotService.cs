using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Toobit.Agent.Core.Configuration;
using Toobit.Agent.Core.Services;

namespace Toobit.Agent.Brain;

/// <summary>
/// Long-polling Telegram bot interface. Authorized users can chat directly with
/// the agent using the same ChatService / Trading plugin as the autonomous loop.
/// The bot token and optional allow-list can be set in appsettings.json, Agent
/// environment variables, or the classic TELEGRAM_* environment variables.
/// </summary>
public sealed class TelegramBotService : BackgroundService
{
    private readonly ILogger<TelegramBotService> _logger;
    private readonly IOptions<AgentOptions> _options;
    private readonly ChatService _chat;
    private readonly IExchangeService _exchange;
    private readonly object _ownerGate = new();
    private readonly string _ownerFile;

    public TelegramBotService(
        ILogger<TelegramBotService> logger,
        IOptions<AgentOptions> options,
        ChatService chat,
        IExchangeService exchange)
    {
        _logger = logger;
        _options = options;
        _chat = chat;
        _exchange = exchange;

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".toobit-agent");
        Directory.CreateDirectory(directory);
        _ownerFile = Path.Combine(directory, "telegram-owner.txt");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tg = _options.Value.Telegram;
        var token = tg.BotToken?.Trim();
        if (!tg.Enabled || string.IsNullOrWhiteSpace(token))
        {
            _logger.LogInformation("Telegram bot is disabled (Agent:Telegram:BotToken is empty).");
            return;
        }

        var apiBase = string.IsNullOrWhiteSpace(tg.ApiUrl)
            ? "https://api.telegram.org"
            : tg.ApiUrl.TrimEnd('/');
        var pollTimeout = Math.Clamp(tg.PollTimeoutSeconds, 0, 50);

        using var http = CreateHttpClient(tg.Proxy, pollTimeout);

        var allowed = ParseAllowed(tg.AllowedUserIds);
        if (allowed.Count == 0)
            LoadOwner(allowed);

        if (!await ConnectAsync(http, apiBase, token, allowed, stoppingToken))
            return;

        long offset = 0;
        var retryDelay = 2;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var updates = await GetUpdatesAsync(http, apiBase, token, offset, pollTimeout, stoppingToken);
                retryDelay = 2;

                foreach (var update in updates)
                {
                    offset = Math.Max(offset, update.UpdateId + 1);
                    if (update.Message is not null)
                        await HandleMessageAsync(http, apiBase, token, update.Message, allowed, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (TelegramApiException ex) when (ex.StatusCode is 401 or 404)
            {
                _logger.LogError("Telegram rejected the bot token (HTTP {StatusCode}). Check Agent:Telegram:BotToken.", ex.StatusCode);
                break;
            }
            catch (Exception ex)
            {
                var sanitized = Sanitize(ex.Message, token);
                if (ex is TelegramApiException { StatusCode: 409 })
                    _logger.LogWarning("Telegram conflict: this bot token is polling in two places (e.g. Railway and local). Stop one copy. Retrying in {Delay}s.", retryDelay);
                else
                    _logger.LogWarning("Telegram polling error: {Error}. Retrying in {Delay}s.", sanitized, retryDelay);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(retryDelay), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                retryDelay = Math.Min(retryDelay * 2, 60);
            }
        }
    }

    private async Task<bool> ConnectAsync(
        HttpClient http,
        string apiBase,
        string token,
        HashSet<long> allowed,
        CancellationToken ct)
    {
        var delay = 2;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var username = await GetMeAsync(http, apiBase, token, ct);
                _logger.LogInformation("Telegram bot connected as @{Username}", username);
                await SetCommandsAsync(http, apiBase, token, ct);
                if (allowed.Count > 0)
                    _logger.LogInformation("Telegram allow-list contains {Count} user(s).", allowed.Count);
                else
                    _logger.LogInformation("Telegram allow-list is empty; the first user who messages the bot becomes its owner.");
                return true;
            }
            catch (TelegramApiException ex) when (ex.StatusCode is 401 or 404)
            {
                _logger.LogError("Telegram rejected the bot token (HTTP {StatusCode}). Check Agent:Telegram:BotToken.", ex.StatusCode);
                return false;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Could not reach Telegram ({Error}). Retrying in {Delay}s. Set Agent:Telegram:Proxy or Agent:Telegram:ApiUrl if Telegram is filtered.",
                    Sanitize(ex.Message, token),
                    delay);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(delay), ct);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                delay = Math.Min(delay * 2, 60);
            }
        }
        return false;
    }

    private async Task HandleMessageAsync(
        HttpClient http,
        string apiBase,
        string token,
        TelegramMessage message,
        HashSet<long> allowed,
        CancellationToken ct)
    {
        if (!message.IsPrivate)
        {
            _logger.LogDebug("Ignoring non-private Telegram chat {ChatId}", message.ChatId);
            return;
        }

        var newOwner = false;
        if (!IsAuthorized(message.UserId, allowed, out newOwner))
        {
            _logger.LogWarning("Blocked unauthorized Telegram user {UserId}", message.UserId);
            await SendMessageAsync(
                http, apiBase, token, message.ChatId,
                $"Not authorized. Your Telegram user ID is {message.UserId}. " +
                "Add it to Agent:Telegram:AllowedUserIds (or TELEGRAM_ALLOWED_USER_IDS).",
                ct);
            return;
        }

        if (newOwner)
            _logger.LogInformation("Telegram user {UserId} registered as the bot owner.", message.UserId);

        var text = message.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            await SendMessageAsync(http, apiBase, token, message.ChatId, "I can only read text messages.", ct);
            return;
        }

        var sessionId = $"tg:{message.ChatId}";
        string? reply = null;
        string? chartUrl = null;
        var handled = true;

        if (text.StartsWith('/'))
        {
            var command = text.Split(' ', 2)[0].Split('@')[0].ToLowerInvariant();
            reply = command switch
            {
                "/start" or "/help" => HelpText(),
                "/id" => $"Your Telegram user ID is {message.UserId}",
                "/reset" => ResetConversation(sessionId),
                "/status" => await BuildStatusAsync(ct),
                "/chart" => ChartText(out chartUrl),
                _ => null
            };
            if (reply is null)
                handled = false;
        }
        else
        {
            handled = false;
        }

        if (!handled)
        {
            await SendTypingAsync(http, apiBase, token, message.ChatId, ct);
            try
            {
                reply = await _chat.SendAsync(sessionId, text, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpOperationException ex) when (ex.StatusCode == HttpStatusCode.PaymentRequired)
            {
                _logger.LogError(ex, "LLM quota exhausted (HTTP 402) for chat {ChatId}", message.ChatId);
                reply = "LLM quota exhausted (HTTP 402): the configured model's free activity has ended or needs credit. " +
                        "Set Agent__Llm__Model / Agent__Llm__Endpoint / Agent__Llm__ApiKey to a funded provider and restart the bot.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Telegram chat error for chat {ChatId}", message.ChatId);
                reply = "Sorry, something went wrong while processing your message. Check the server logs and try again.";
            }
        }

        if (newOwner)
            reply = $"You are now the bot owner (Telegram id {message.UserId}). Only you can use it.\n\n" + reply;

        await SendMessageAsync(http, apiBase, token, message.ChatId, reply ?? "(empty response)", ct, chartUrl);
    }

    private string ChartText(out string? url)
    {
        url = _options.Value.Web.PublicUrl?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            url = null;
            return "The Mini App URL is not configured on the server yet. " +
                   "Set Agent__Web__PublicUrl (or WEB_PUBLIC_URL) to the public HTTPS URL of the web host, then try /chart again.";
        }
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var configured = url;
            url = null;
            return $"The configured Mini App URL '{configured}' must be a public https:// URL (Telegram requirement).";
        }
        return "📈 Live Toobit chart — tap below to open the Mini App:";
    }

    private string ResetConversation(string sessionId)
    {
        _chat.Reset(sessionId);
        return "Conversation reset.";
    }

    private static string HelpText() =>
        "Toobit Agent chat — talk in plain language, e.g.\n" +
        "• analyze BTC-SWAP-USDT on 4h\n" +
        "• show my balances and positions\n" +
        "• set leverage 10x on BTC-SWAP-USDT\n" +
        "• long 0.001 BTC-SWAP-USDT with SL 49000 TP 51000\n\n" +
        "Commands:\n" +
        "/status — spot/futures balances and open positions\n" +
        "/chart — open the live chart (Telegram Mini App)\n" +
        "/reset — clear this conversation\n" +
        "/id — show your Telegram user ID\n" +
        "/help — show this message";

    private async Task<string> BuildStatusAsync(CancellationToken ct)
    {
        var spot = await _exchange.GetSpotBalancesAsync(ct);
        var futures = await _exchange.GetFuturesBalancesAsync(ct);
        var positions = await _exchange.GetPositionsAsync(ct: ct);

        var sb = new StringBuilder();

        if (spot.Success && spot.Data is not null)
        {
            sb.AppendLine("Spot:");
            var spotRows = spot.Data.Balances
                .Where(b => b.Total != 0 || b.Free != 0 || b.Locked != 0)
                .ToList();
            if (spotRows.Count == 0)
                sb.AppendLine("- (empty)");
            else
                foreach (var b in spotRows)
                    sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                        $"- {b.Asset}: free {b.Free}, locked {b.Locked}, total {b.Total}"));
        }
        else
        {
            sb.AppendLine($"Spot: error - {spot.Error?.Message ?? spot.Error?.ErrorType.ToString() ?? "unknown error"}");
        }

        if (futures.Success && futures.Data is not null)
        {
            sb.AppendLine("Futures:");
            var futuresRows = futures.Data.Where(b => b.TotalBalance != 0 || b.AvailableBalance != 0).ToList();
            if (futuresRows.Count == 0)
                sb.AppendLine("- (empty)");
            else
                foreach (var b in futuresRows)
                    sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                        $"- {b.Asset}: total {b.TotalBalance}, available {b.AvailableBalance}, position margin {b.PositionMargin}"));
        }
        else
        {
            sb.AppendLine($"Futures: error - {futures.Error?.Message ?? futures.Error?.ErrorType.ToString() ?? "unknown error"}");
        }

        if (positions.Success && positions.Data is not null)
        {
            var open = positions.Data.Where(p => p.Position != 0).ToList();
            sb.AppendLine(open.Count == 0 ? "Positions: none" : "Positions:");
            foreach (var p in open)
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"- {p.Symbol} {p.PositionSide}: qty {p.Position}, avg {p.AveragePrice}, leverage {p.Leverage}x, uPnL {p.UnrealizedPnl}"));
        }
        else
        {
            sb.AppendLine($"Positions: error - {positions.Error?.Message ?? positions.Error?.ErrorType.ToString() ?? "unknown error"}");
        }

        return sb.ToString().TrimEnd();
    }

    private bool IsAuthorized(long userId, HashSet<long> allowed, out bool newOwner)
    {
        newOwner = false;
        lock (_ownerGate)
        {
            if (allowed.Count > 0)
                return allowed.Contains(userId);

            LoadOwnerUnlocked(allowed);
            if (allowed.Count > 0)
                return allowed.Contains(userId);

            allowed.Add(userId);
            try
            {
                File.WriteAllText(_ownerFile, userId.ToString(CultureInfo.InvariantCulture));
                newOwner = true;
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Could not persist Telegram owner id to {Path}", _ownerFile);
                newOwner = true;
            }
            return true;
        }
    }

    private void LoadOwner(HashSet<long> allowed)
    {
        lock (_ownerGate)
        {
            LoadOwnerUnlocked(allowed);
        }
    }

    private void LoadOwnerUnlocked(HashSet<long> allowed)
    {
        if (!File.Exists(_ownerFile))
            return;

        try
        {
            var text = File.ReadAllText(_ownerFile).Trim();
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ownerId))
                allowed.Add(ownerId);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Could not read Telegram owner file {Path}", _ownerFile);
        }
    }

    private static HashSet<long> ParseAllowed(string? raw)
    {
        var result = new HashSet<long>();
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        foreach (var part in raw.Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                result.Add(id);
        }
        return result;
    }

    private static HttpClient CreateHttpClient(string? proxy, int pollTimeoutSeconds)
    {
        var handler = new HttpClientHandler();
        if (!string.IsNullOrWhiteSpace(proxy))
        {
            if (Uri.TryCreate(proxy.Trim(), UriKind.Absolute, out var proxyUri))
            {
                handler.Proxy = new WebProxy(proxyUri);
                handler.UseProxy = true;
            }
        }

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(Math.Max(15, pollTimeoutSeconds + 15))
        };
    }

    private static async Task<string> GetMeAsync(HttpClient http, string apiBase, string token, CancellationToken ct)
    {
        var body = await GetRawAsync(http, $"{apiBase}/bot{token}/getMe", ct);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        EnsureOk(root, body);
        if (root.TryGetProperty("result", out var result) &&
            result.TryGetProperty("username", out var username))
            return username.GetString() ?? "unknown";
        return "unknown";
    }

    private static async Task SetCommandsAsync(HttpClient http, string apiBase, string token, CancellationToken ct)
    {
        var payload = new
        {
            commands = new[]
            {
                new { command = "status", description = "Spot/futures balances and open positions" },
                new { command = "reset", description = "Clear this conversation" },
                new { command = "id", description = "Show your Telegram user ID" },
                new { command = "help", description = "Show help" }
            }
        };

        try
        {
            await PostJsonAsync(http, $"{apiBase}/bot{token}/setMyCommands", payload, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The command menu is a nicety; polling must not stop because of it.
        }
    }

    private static async Task<List<TelegramUpdate>> GetUpdatesAsync(
        HttpClient http,
        string apiBase,
        string token,
        long offset,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var url = $"{apiBase}/bot{token}/getUpdates?offset={offset}&timeout={timeoutSeconds}";
        var body = await GetRawAsync(http, url, ct);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        EnsureOk(root, body);

        var updates = new List<TelegramUpdate>();
        if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
            return updates;

        foreach (var item in result.EnumerateArray())
        {
            if (!TryGetLong(item, "update_id", out var updateId))
                continue;

            TelegramMessage? message = null;
            if (item.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object)
            {
                if (msg.TryGetProperty("chat", out var chat) &&
                    chat.ValueKind == JsonValueKind.Object &&
                    TryGetLong(chat, "id", out var chatId) &&
                    msg.TryGetProperty("from", out var from) &&
                    from.ValueKind == JsonValueKind.Object &&
                    TryGetLong(from, "id", out var userId))
                {
                    var chatType = chat.TryGetProperty("type", out var type) ? type.GetString() : null;
                    var text = msg.TryGetProperty("text", out var textElement) && textElement.ValueKind == JsonValueKind.String
                        ? textElement.GetString()
                        : null;
                    message = new TelegramMessage(chatId, userId, chatType == "private", text);
                }
            }

            updates.Add(new TelegramUpdate(updateId, message));
        }

        return updates;
    }

    private async Task SendTypingAsync(HttpClient http, string apiBase, string token, long chatId, CancellationToken ct)
    {
        try
        {
            await PostJsonAsync(http, $"{apiBase}/bot{token}/sendChatAction", new
            {
                chat_id = chatId,
                action = "typing"
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Typing indicator failures are harmless.
        }
    }

    private async Task SendMessageAsync(
        HttpClient http,
        string apiBase,
        string token,
        long chatId,
        string text,
        CancellationToken ct,
        string? webAppUrl = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            text = "(empty response)";

        foreach (var chunk in SplitMessage(text, 4000))
        {
            try
            {
                var payload = new Dictionary<string, object?>
                {
                    ["chat_id"] = chatId,
                    ["text"] = chunk,
                    ["disable_web_page_preview"] = true
                };
                if (!string.IsNullOrWhiteSpace(webAppUrl))
                {
                    payload["reply_markup"] = new
                    {
                        inline_keyboard = new[]
                        {
                            new[] { new { text = "📈 Open live chart", web_app = new { url = webAppUrl } } }
                        }
                    };
                }
                await PostJsonAsync(http, $"{apiBase}/bot{token}/sendMessage", payload, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Telegram sendMessage failed: {Error}", Sanitize(ex.Message, token));
                break;
            }
        }
    }

    private static async Task<string> GetRawAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var description = ExtractDescription(body);
            throw new TelegramApiException(
                $"Telegram API HTTP {(int)response.StatusCode}: {description}",
                (int)response.StatusCode);
        }
        return body;
    }

    private static async Task<string> PostJsonAsync(HttpClient http, string url, object payload, CancellationToken ct)
    {
        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(url, content, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var description = ExtractDescription(body);
            throw new TelegramApiException(
                $"Telegram API HTTP {(int)response.StatusCode}: {description}",
                (int)response.StatusCode);
        }
        return body;
    }

    private static void EnsureOk(JsonElement root, string body)
    {
        if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
            return;

        var description = root.TryGetProperty("description", out var desc)
            ? desc.GetString()
            : null;
        throw new TelegramApiException(description ?? "Telegram API returned ok=false", null, body);
    }

    private static string ExtractDescription(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("description", out var desc))
                return desc.GetString() ?? body;
        }
        catch (JsonException)
        {
            // Fall through to the raw body below.
        }
        return body.Length > 200 ? body[..200] : body;
    }

    private static bool TryGetLong(JsonElement element, string property, out long value)
    {
        value = 0;
        return element.TryGetProperty(property, out var el) &&
               el.ValueKind == JsonValueKind.Number &&
               el.TryGetInt64(out value);
    }

    private static IEnumerable<string> SplitMessage(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            yield return text;
            yield break;
        }

        var index = 0;
        while (index < text.Length)
        {
            var length = Math.Min(maxLength, text.Length - index);
            if (index + length < text.Length)
            {
                var newline = text.LastIndexOf('\n', index + length - 1, length);
                if (newline > index + maxLength / 2)
                    length = newline - index + 1;
            }

            yield return text.Substring(index, length);
            index += length;
        }
    }

    private static string Sanitize(string message, string token)
    {
        if (string.IsNullOrEmpty(message) || string.IsNullOrEmpty(token))
            return message;
        return message.Replace(token, "***", StringComparison.Ordinal);
    }

    private sealed record TelegramUpdate(long UpdateId, TelegramMessage? Message);

    private sealed record TelegramMessage(long ChatId, long UserId, bool IsPrivate, string? Text);

    private sealed class TelegramApiException : Exception
    {
        public TelegramApiException(string message, int? statusCode, string? body = null)
            : base(message)
        {
            StatusCode = statusCode;
            Body = body;
        }

        public int? StatusCode { get; }
        public string? Body { get; }
    }
}
