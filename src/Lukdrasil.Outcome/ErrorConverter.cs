using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lukdrasil.Outcome;

// For messages, audit records and the like. A response never gets here, so the JSON holds what the client must not see.
internal sealed class ErrorConverter : JsonConverter<Error>
{
    public override Error Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException(
        $"The JSON does not say which type of {nameof(Error)} it is. Deserialize the derived type, for example {nameof(NotFoundError)}.");

    public override void Write(Utf8JsonWriter writer, Error value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, value.GetType(), options);
}
