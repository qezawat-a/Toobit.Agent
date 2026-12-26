using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Toobit.Agent.Core.Configuration;

namespace Toobit.Agent.Web;

/// <summary>
/// Telegram Mini App authentication: validates initData with the official
/// HMAC check (secret = HMAC-SHA256(key "WebAppData", bot token); data-check
/// string = all fields except hash, sorted "key=value" joined by '\n') and
/// issues short-lived session tokens the Mini App sends as
/// X-OpenTick-Token (and ?token= on the SSE stream).
/// When auth is not required (no bot token/allow-list configured, or
/// Agent:Web:RequireTelegramAuth=false) every request passes as user 0.
/// </summary>
public sealed class TelegramAuthService
{
    private readonly AgentOptions _options;
    private readonly ConcurrentDictionary<string, (long UserId, DateTimeOffset Expires)> _sessions = new();

    public TelegramAuthService(IOptions<AgentOptions> options)
    {
        _options = options.Value;
    }

    public bool RequireAuth =>
        _options.Web.RequireTelegramAuth ??
        (!string.IsNullOrWhiteSpace(_options.Telegram.BotToken) &&
         !string.IsNullOrWhiteSpace(_options.Telegram.AllowedUserIds));

    public bool TryValidateInitData(string? initData, out long userId, out string? firstName, out string? error)
    {
        userId = 0;
        firstName = null;
        error = null;
        var botToken = _options.Telegram.BotToken;
        if (string.IsNullOrWhiteSpace(botToken))
        {
            error = "Telegram bot token is not configured on the server";
            return false;
        }
        if (string.IsNullOrWhiteSpace(initData))
        {
            error = "Missing initData (open the Mini App from Telegram)";
            return false;
        }

        var fields = new Dictionary<string, string>();
        foreach (var pair in initData.Split('&'))
        {
            var idx = pair.IndexOf('=');
            if (idx <= 0) continue;
            fields[Uri.UnescapeDataString(pair[..idx])] = Uri.UnescapeDataString(pair[(idx + 1)..]);
        }
        if (!fields.TryGetValue("hash", out var hash) || string.IsNullOrWhiteSpace(hash))
        {
            error = "initData has no hash";
            return false;
        }

        var checkString = string.Join("\n",
            fields.Where(kv => kv.Key != "hash")
                  .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                  .Select(kv => $"{kv.Key}={kv.Value}"));

        byte[] secret;
        using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("WebAppData")))
            secret = hmac.ComputeHash(Encoding.UTF8.GetBytes(botToken));
        byte[] expected;
        using (var hmac = new HMACSHA256(secret))
            expected = hmac.ComputeHash(Encoding.UTF8.GetBytes(checkString));
        var provided = Convert.FromHexString(hash);
        if (provided.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(provided, expected))
        {
            error = "initData signature mismatch";
            return false;
        }

        if (fields.TryGetValue("auth_date", out var authDateRaw) &&
            long.TryParse(authDateRaw, out var authDate))
        {
            var age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - authDate;
            if (age > _options.Web.MaxAuthAgeSeconds || age < -60)
            {
                error = "initData is stale; reopen the Mini App";
                return false;
            }
        }

        if (!fields.TryGetValue("user", out var userJson))
        {
            error = "initData has no user";
            return false;
        }
        try
        {
            using var doc = JsonDocument.Parse(userJson);
            userId = doc.RootElement.GetProperty("id").GetInt64();
            if (doc.RootElement.TryGetProperty("first_name", out var fn))
                firstName = fn.GetString();
        }
        catch
        {
            error = "initData user is malformed";
            return false;
        }

        var allowed = _options.Telegram.AllowedUserIds;
        if (!string.IsNullOrWhiteSpace(allowed))
        {
            var ids = allowed.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => long.TryParse(s.Trim(), out var v) ? (long?)v : null)
                .Where(v => v.HasValue)
                .Select(v => v!.Value)
                .ToHashSet();
            if (ids.Count > 0 && !ids.Contains(userId))
            {
                error = "This Telegram user is not allow-listed";
                return false;
            }
        }
        return true;
    }

    public string IssueToken(long userId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        _sessions[token] = (userId, DateTimeOffset.UtcNow.AddHours(12));
        return token;
    }

    public bool TryValidateToken(string? token, out long userId)
    {
        userId = 0;
        if (!RequireAuth) return true;
        if (string.IsNullOrWhiteSpace(token)) return false;
        if (!_sessions.TryGetValue(token, out var session)) return false;
        if (session.Expires < DateTimeOffset.UtcNow)
        {
            _sessions.TryRemove(token, out _);
            return false;
        }
        userId = session.UserId;
        return true;
    }
}
