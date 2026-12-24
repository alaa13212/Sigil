using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sigil.Infrastructure.Parsing.Models;

internal interface ISentryValuesWrapper<TItem>
{
    List<TItem>? Values { get; set; }
}

/// <summary>
/// Handles deserialization of Sentry "values" wrappers which can be in two formats:
/// 1. Direct array: [...]
/// 2. Wrapped object: {"values": [...]}
/// Used for breadcrumbs, exceptions, and threads.
/// </summary>
internal abstract class SentryValuesConverter<TWrapper, TItem> : JsonConverter<TWrapper?>
    where TWrapper : class, ISentryValuesWrapper<TItem>, new()
{
    public override TWrapper? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            using var array = JsonDocument.ParseValue(ref reader);
            return new TWrapper { Values = ReadItems(array.RootElement, options) };
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            // Parse the object manually to avoid infinite recursion
            // (calling Deserialize<TWrapper> would re-enter this converter)
            var wrapper = new TWrapper();
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.TryGetProperty("values", out var valuesElement))
            {
                wrapper.Values = ReadItems(valuesElement, options);
            }
            return wrapper;
        }

        throw new JsonException($"Unexpected token type: {reader.TokenType}");
    }

    protected virtual List<TItem>? ReadItems(JsonElement values, JsonSerializerOptions options) => values.Deserialize<List<TItem>>(options);

    public override void Write(Utf8JsonWriter writer, TWrapper? value, JsonSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        writer.WritePropertyName("values");
        JsonSerializer.Serialize(writer, value.Values, options);
        writer.WriteEndObject();
    }
}

/// <summary>Breadcrumbs only tell what came before, so one that cannot be read is left out instead of discarding the event.</summary>
internal sealed class SentryBreadcrumbsValuesConverter : SentryValuesConverter<SentryBreadcrumbs, SentryBreadcrumb>
{
    protected override List<SentryBreadcrumb>? ReadItems(JsonElement values, JsonSerializerOptions options)
    {
        if (values.ValueKind != JsonValueKind.Array) return null;

        var breadcrumbs = new List<SentryBreadcrumb>();
        foreach (var value in values.EnumerateArray())
        {
            try
            {
                if (value.Deserialize<SentryBreadcrumb>(options) is { } breadcrumb)
                    breadcrumbs.Add(breadcrumb);
            }
            catch (JsonException)
            {
                // Left out
            }
        }

        return breadcrumbs;
    }
}

internal sealed class SentryExceptionDataValuesConverter : SentryValuesConverter<SentryExceptionData, SentryException>;
internal sealed class SentryThreadDataValuesConverter : SentryValuesConverter<SentryThreadData, SentryThread>;
