using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using CryptoExchange.Net.Objects;

namespace Toobit.Agent.Core.Services;

/// <summary>
/// Serializes official Toobit.Net results for MCP / LLM tool output.
///
/// Toobit.Net's response models are designed for deserialization. Some of them
/// carry custom <see cref="JsonConverter"/> implementations whose Write path is
/// not safe (for example the exchange-info symbol filters recurse until the
/// process stack overflows). This formatter walks the public model properties
/// itself and bypasses those converters, while still honoring official JSON
/// property names, enum string values and null-omission.
/// </summary>
public static class ToobitResultFormatter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly ConcurrentDictionary<Type, PropertyPlan[]> PropertyPlans = new();

    public static string Format<T>(HttpResult<T> result) =>
        result.Success
            ? JsonSerializer.Serialize(Sanitize(result.Data), JsonOptions)
            : FormatError(result.Error);

    public static string Format(HttpResult result) =>
        result.Success
            ? "{\"success\":true}"
            : FormatError(result.Error);

    public static string FormatError(Error? error) =>
        JsonSerializer.Serialize(new
        {
            success = false,
            error = error?.Message ?? error?.ErrorType.ToString(),
            code = error?.Code,
            errorCode = error?.ErrorCode,
            type = error?.ErrorType.ToString(),
            transient = error?.IsTransient
        }, JsonOptions);

    public static string Error(string message, string? code = null) =>
        JsonSerializer.Serialize(new { success = false, error = message, code }, JsonOptions);

    /// <summary>
    /// Serialize an arbitrary object graph through the same safe model walk used
    /// for <see cref="Format{T}"/>. Use this for anonymous wrappers that contain
    /// official Toobit.Net models.
    /// </summary>
    public static string Serialize(object? value) =>
        JsonSerializer.Serialize(Sanitize(value), JsonOptions);

    private static object? Sanitize(object? value)
    {
        if (value is null)
            return null;

        var type = value.GetType();
        if (IsScalar(type))
            return value;

        if (value is IDictionary dictionary)
        {
            var result = new Dictionary<string, object?>();
            foreach (DictionaryEntry entry in dictionary)
                result[entry.Key?.ToString() ?? string.Empty] = Sanitize(entry.Value);
            return result;
        }

        if (value is IEnumerable enumerable)
        {
            var result = new List<object?>();
            foreach (var item in enumerable)
                result.Add(Sanitize(item));
            return result;
        }

        var plans = PropertyPlans.GetOrAdd(type, BuildPlans);
        var obj = new Dictionary<string, object?>(plans.Length);
        foreach (var plan in plans)
        {
            var propertyValue = plan.Property.GetValue(value);
            if (plan.IgnoreCondition == JsonIgnoreCondition.WhenWritingNull && propertyValue is null)
                continue;
            if (plan.IgnoreCondition == JsonIgnoreCondition.WhenWritingDefault && IsDefault(propertyValue))
                continue;
            obj[plan.Name] = Sanitize(propertyValue);
        }

        return obj;
    }

    private static bool IsScalar(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type == typeof(string)
        || type == typeof(decimal)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(TimeSpan)
        || type == typeof(DateOnly)
        || type == typeof(TimeOnly)
        || type == typeof(Guid)
        || type == typeof(Uri)
        || type == typeof(JsonElement)
        || type == typeof(JsonDocument)
        || type == typeof(byte[]);

    private static bool IsDefault(object? value) =>
        value is null
        || (value.GetType().IsValueType && value.Equals(Activator.CreateInstance(value.GetType())));

    private static PropertyPlan[] BuildPlans(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetIndexParameters().Length == 0)
            .Select(property =>
            {
                var ignore = property.GetCustomAttribute<JsonIgnoreAttribute>();
                var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                    ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);
                return new PropertyPlan(property, name, ignore?.Condition ?? JsonIgnoreCondition.Never);
            })
            .Where(plan => plan.IgnoreCondition != JsonIgnoreCondition.Always)
            .ToArray();

    private sealed record PropertyPlan(
        PropertyInfo Property,
        string Name,
        JsonIgnoreCondition IgnoreCondition);
}
