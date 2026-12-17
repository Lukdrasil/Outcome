using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lukdrasil.Outcome;

// A result is control flow, not a contract. An endpoint with WithOutcome() or ToHttpResult() never gets here; a result inside another
// object or a message would, and its shape would mean nothing to the reader.
/// <summary>Throws for a result: it is not serializable. Public for the JSON source generator.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class NotSerializableConverter : JsonConverter<object>
{
    /// <inheritdoc/>
    public override bool CanConvert(Type typeToConvert) => true;

    /// <summary>Throws: a result is not serializable.</summary>
    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw Unsupported(typeToConvert);

    /// <summary>Throws: a result is not serializable.</summary>
    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        throw Unsupported(value.GetType());

    private static NotSupportedException Unsupported(Type type) => new(
        $"'{type}' is not serializable. Return it from an endpoint of a group with WithOutcome(), or answer with ToHttpResult(); "
        + "anywhere else, serialize the value or the error.");
}
