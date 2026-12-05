namespace Toobit.Agent.Core.Models;

/// <summary>
/// Simple result wrapper used by agent-facing helpers that are not direct
/// exchange calls. Exchange calls return the official CryptoExchange.Net
/// <c>HttpResult</c> / <c>WebSocketResult</c> types instead.
/// </summary>
public sealed class AgentResult<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    public string? Error { get; init; }
    public string? ErrorCode { get; init; }

    public static AgentResult<T> Ok(T data) => new() { Success = true, Data = data };
    public static AgentResult<T> Fail(string error, string? code = null) =>
        new() { Success = false, Error = error, ErrorCode = code };
}
