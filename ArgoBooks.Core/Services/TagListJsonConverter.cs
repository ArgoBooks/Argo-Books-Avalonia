namespace ArgoBooks.Core.Services;

/// <summary>
/// Reads a customer's tags from a list or from one comma-separated string, and writes a list.
/// The AI spreadsheet import can hand the tags back either way.
/// </summary>
public sealed class TagListJsonConverter : JsonConverter<List<string>>
{
    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return [];
            case JsonTokenType.String:
                return CustomerTags.Parse(reader.GetString());
            case JsonTokenType.StartArray:
                var tags = new List<string>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.String && CustomerTags.Clean(reader.GetString()) is { } tag)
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

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var tag in value)
            writer.WriteStringValue(tag);
        writer.WriteEndArray();
    }
}
