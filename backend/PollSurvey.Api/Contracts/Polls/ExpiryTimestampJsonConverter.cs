using System.Text.Json;
using System.Text.Json.Serialization;

namespace PollSurvey.Api.Contracts.Polls;

public sealed class ExpiryTimestampJsonConverter : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.String &&
            HasExplicitOffset(reader.GetString()!) &&
            reader.TryGetDateTimeOffset(out var timestamp))
        {
            return timestamp;
        }

        throw new JsonException("Provide an ISO 8601 timestamp with Z or an explicit UTC offset.", "expiresAtUtc", null, null);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is DateTimeOffset timestamp)
        {
            writer.WriteStringValue(timestamp);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static bool HasExplicitOffset(string value) => value.EndsWith('Z') ||
        (value.Length >= 6 && (value[^6] is '+' or '-') && value[^3] == ':');
}
