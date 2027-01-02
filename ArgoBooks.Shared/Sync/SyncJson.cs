using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Shared.Sync;

/// <summary>The JSON settings the desktop and the phone both read and write sync payloads with, so the two never disagree about a name or an enum.</summary>
public static class SyncJson
{
    public static JsonSerializerOptions Options { get; } = Create(indented: false);

    /// <summary>The same settings with indenting, for fixtures and diagnostics.</summary>
    public static JsonSerializerOptions Indented { get; } = Create(indented: true);

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = indented,
            // A number or an unknown name where an enum is expected must fail, because guessing a value could book the wrong thing.
            Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    public static byte[] Serialize<T>(T value, bool indented = false) =>
        JsonSerializer.SerializeToUtf8Bytes(value, indented ? Indented : Options);

    /// <summary>Reads <typeparamref name="T"/> from UTF-8 JSON, throwing <see cref="JsonException"/> when it is missing or malformed.</summary>
    public static T Deserialize<T>(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize<T>(utf8Json, Options) ?? throw new JsonException($"Expected a {typeof(T).Name} but the payload was null.");
}
