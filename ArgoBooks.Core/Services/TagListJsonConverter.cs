using System.Buffers;
using System.Text;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Reads a customer's tags from a list or from one comma-separated string, and writes a list.
/// The AI spreadsheet import can hand the tags back either way.
/// </summary>
public sealed class TagListJsonConverter : JsonConverter<List<string>>
{
    // The AI import can send "tags": null, which has to become an empty list rather than no list at all.
    public override bool HandleNull => true;

    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return [];
            case JsonTokenType.String:
            case JsonTokenType.Number:
                return CustomerTags.Parse(Text(ref reader));
            case JsonTokenType.StartArray:
                var tags = new List<string>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType is JsonTokenType.String or JsonTokenType.Number && CustomerTags.Clean(Text(ref reader)) is { } tag)
                        CustomerTags.Add(tags, tag);
                    else if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject)
                        reader.Skip();
                }
                return tags;
            default:
                reader.Skip();
                return [];
        }
    }

    // A number such as a year is a tag written without quotes, so it is kept exactly as written.
    private static string? Text(ref Utf8JsonReader reader) => reader.TokenType == JsonTokenType.Number
        ? Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan)
        : reader.GetString();

    public override void Write(Utf8JsonWriter writer, List<string>? value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var tag in value ?? [])
            writer.WriteStringValue(tag);
        writer.WriteEndArray();
    }
}
