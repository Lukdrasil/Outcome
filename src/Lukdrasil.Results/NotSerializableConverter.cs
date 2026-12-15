using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lukdrasil.Results;

// A result is control flow, not a contract. An endpoint that returns one without the HTTP mapping would
// otherwise answer every failure with 200, so serialization fails with the way out instead.
internal sealed class NotSerializableConverter : JsonConverter<object>
{
    public override bool CanConvert(Type typeToConvert) => true;

    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw Unsupported(typeToConvert);

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        throw Unsupported(value.GetType());

    private static NotSupportedException Unsupported(Type type) => new(
        $"'{type}' is not serializable. In a minimal API endpoint, call WithResultMapping() from Lukdrasil.Results.AspNetCore "
        + "on the endpoint or its group. Anywhere else, serialize the value or the error.");
}
