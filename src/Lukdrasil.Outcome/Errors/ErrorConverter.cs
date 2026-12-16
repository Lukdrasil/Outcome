using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lukdrasil.Outcome;

// For messages, audit records and the like. A response never gets here, so the JSON holds what the client must not see.
/// <summary>Writes an error with the members of its own type. Public for the JSON source generator.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ErrorConverter : JsonConverter<Error>
{
    /// <summary>Throws: the JSON does not say which type of error it is.</summary>
    public override Error Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException(
        $"The JSON does not say which type of {nameof(Error)} it is. Deserialize the derived type, for example {nameof(NotFoundError)}.");

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, Error value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options.GetTypeInfo(value.GetType()));
}
