using System.Text.Json;
using System.Text.Json.Serialization;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Storage;

/// <summary>
/// Reads a stored focus strictness tolerantly. The removed "Gentle" mode and its old number 0 load as
/// Normal, so settings, contexts and imports saved before 1.3.2 never fail. Normal and Strict keep their
/// old numbers (1 and 2). Writes use the enum name.
/// </summary>
public sealed class FocusStrictnessJsonConverter : JsonConverter<FocusStrictness>
{
    public override FocusStrictness Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            string? text = reader.GetString();
            // The removed value is the only migration case; unknown text stays an error like before.
            if (string.Equals(text, "Gentle", StringComparison.OrdinalIgnoreCase)) return FocusStrictness.Normal;
            if (string.Equals(text, nameof(FocusStrictness.Normal), StringComparison.OrdinalIgnoreCase)) return FocusStrictness.Normal;
            if (string.Equals(text, nameof(FocusStrictness.Strict), StringComparison.OrdinalIgnoreCase)) return FocusStrictness.Strict;
            throw new JsonException("Unknown focus strictness.");
        }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number))
            return number == (int)FocusStrictness.Strict ? FocusStrictness.Strict : FocusStrictness.Normal;
        throw new JsonException("Invalid focus strictness.");
    }

    public override void Write(Utf8JsonWriter writer, FocusStrictness value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
