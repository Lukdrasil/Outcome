using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Lukdrasil.Outcome;

// Writes a problem byte for byte as ProblemHttpResult does, in half the time. An IProblemDetailsService may change the problem, and JSON
// settings or field errors set to null may write it differently: then ProblemHttpResult writes it.
internal static class ProblemWriter
{
    // What ProblemHttpResult fills in when a problem leaves it empty, for every status of an error.
    private static readonly (string? Type, string? Title)[] _defaults = [.. Enumerable.Range(400, 200).Select(Default)];

    // Null for settings that write a problem differently. Options do not change once used, so this is decided once for each.
    private static readonly ConditionalWeakTable<JsonSerializerOptions, Layout?> _layouts = [];

    // The types of the members written here. A converter for one of them writes it differently.
    private static readonly Type[] _memberTypes =
    [
        typeof(string), typeof(int), typeof(int?), typeof(string[]), typeof(IDictionary<string, string[]>), typeof(IDictionary<string, object?>),
        typeof(Dictionary<string, string?[]>), typeof(object),
    ];

    /// <summary>Null when ProblemHttpResult writes the problems of this application.</summary>
    public static Layout? LayoutOf(IServiceProvider services) =>
        services.GetService<IProblemDetailsService>() is null && services.GetService<IOptions<HttpJsonOptions>>()?.Value.SerializerOptions is { } options
            ? _layouts.GetValue(options, Layout.Of)
            : null;

    // A buffer this size or smaller is kept for the next problem.
    private const int KeptBufferSize = 16 * 1024;

    // The writer of the last problem on this thread and the buffer it writes into, kept as System.Text.Json keeps its own. Taken while it
    // writes, so a write that fails leaves it behind.
    [ThreadStatic]
    private static (Layout? Layout, Utf8JsonWriter? Writer, ArrayBufferWriter<byte>? Buffer) t_idle;

    public static Task WriteAsync(HttpContext httpContext, ProblemDetails problem, int status, Layout? layout)
    {
        if (layout is null || problem is HttpValidationProblemDetails { Errors: null })
        {
            return TypedResults.Problem(problem).ExecuteAsync(httpContext);
        }

        (string? type, string? title) = _defaults[status - 400];
        problem.Type ??= type;
        problem.Title ??= title;
        HttpResponse response = httpContext.Response;
        response.StatusCode = status;
        response.ContentType = "application/problem+json";
        (Layout? idleLayout, Utf8JsonWriter? writer, ArrayBufferWriter<byte>? buffer) = t_idle;
        t_idle = default;
        if (writer is null || buffer is null || idleLayout != layout)
        {
            buffer = new();
            writer = new(buffer, layout.WriterOptions);
        }

        Write(writer, problem, status, layout);

        // Only a whole problem reaches the response, as with ASP.NET.
        writer.Flush();
        PipeWriter body = response.BodyWriter;
        body.Write(buffer.WrittenSpan);
        if (buffer.Capacity <= KeptBufferSize)
        {
            buffer.ResetWrittenCount();
            writer.Reset();
            t_idle = (layout, writer, buffer);
        }

        ValueTask<FlushResult> flush = body.FlushAsync();
        if (flush.IsCompletedSuccessfully)
        {
            _ = flush.Result;
            return Task.CompletedTask;
        }

        return flush.AsTask();
    }

    // In the order of ProblemDetails and its JSON attributes: the members, the field errors, then the extension data as it is.
    private static void Write(Utf8JsonWriter writer, ProblemDetails problem, int status, Layout layout)
    {
        JsonSerializerOptions options = layout.Options;
        writer.WriteStartObject();
        if (layout.DefaultTypes[status - 400] is { } defaultType && ReferenceEquals(problem.Type, _defaults[status - 400].Type))
        {
            writer.WriteString(layout.Type, defaultType);
        }
        else
        {
            WriteIfSet(writer, layout.Type, problem.Type);
        }

        WriteIfSet(writer, layout.Title, problem.Title);
        writer.WriteNumber(layout.Status, status);
        WriteIfSet(writer, layout.Detail, problem.Detail);
        WriteIfSet(writer, layout.Instance, problem.Instance);
        if (problem is HttpValidationProblemDetails validation)
        {
            writer.WriteStartObject(layout.Errors);
            if (validation.Errors is Dictionary<string, string[]> errors)
            {
                foreach ((string field, string[] messages) in errors)
                {
                    WriteOfField(writer, field, messages, options);
                }
            }
            else
            {
                foreach ((string field, string[] messages) in validation.Errors)
                {
                    WriteOfField(writer, field, messages, options);
                }
            }

            writer.WriteEndObject();
        }

        // The dictionary ProblemDetails makes is walked without boxing its enumerator.
        if (problem.Extensions is Dictionary<string, object?> extensions)
        {
            foreach ((string name, object? value) in extensions)
            {
                WriteExtension(writer, name, value, options);
            }
        }
        else if (problem.Extensions is not null)
        {
            foreach ((string name, object? value) in problem.Extensions)
            {
                WriteExtension(writer, name, value, options);
            }
        }

        writer.WriteEndObject();
    }

    // Strings and numbers, the common values, are written as their converters write them, without looking the converters up.
    private static void WriteExtension(Utf8JsonWriter writer, string name, object? value, JsonSerializerOptions options)
    {
        writer.WritePropertyName(name);
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case Dictionary<string, string?[]> byField when byField.GetType() == typeof(Dictionary<string, string?[]>):
                // The codes of the fields. Written as the field errors are, which is what the serializer does, in a fraction of the time.
                writer.WriteStartObject();
                foreach ((string field, string?[] items) in byField)
                {
                    WriteOfField(writer, field, items, options);
                }

                writer.WriteEndObject();
                break;
            default:
                JsonSerializer.Serialize(writer, value, options.GetTypeInfo(value.GetType()));
                break;
        }
    }

    // A dictionary that is a value, so its keys follow the policy. Those of the extension data do not.
    private static void WriteOfField(Utf8JsonWriter writer, string field, string?[]? items, JsonSerializerOptions options)
    {
        writer.WritePropertyName(options.DictionaryKeyPolicy?.ConvertName(field) ?? field);
        if (items is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (string? item in items)
        {
            writer.WriteStringValue(item);
        }

        writer.WriteEndArray();
    }

    private static void WriteIfSet(Utf8JsonWriter writer, JsonEncodedText name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    // How problems are written with one JSON settings: the names and the default types encoded once, as the writer would encode them.
    internal sealed class Layout
    {
        private Layout(JsonSerializerOptions options)
        {
            Options = options;
            WriterOptions = new JsonWriterOptions
            {
                Encoder = options.Encoder,
                Indented = options.WriteIndented,
                IndentCharacter = options.IndentCharacter,
                IndentSize = options.IndentSize,
                NewLine = options.NewLine,
                MaxDepth = 64,
                SkipValidation = true,
            };
            Type = Encode("type");
            Title = Encode("title");
            Status = Encode("status");
            Detail = Encode("detail");
            Instance = Encode("instance");
            Errors = Encode("errors");
            DefaultTypes = [.. _defaults.Select(defaults => defaults.Type is { } type ? Encode(type) : (JsonEncodedText?)null)];
        }

        public JsonSerializerOptions Options { get; }

        public JsonWriterOptions WriterOptions { get; }

        public JsonEncodedText Type { get; }

        public JsonEncodedText Title { get; }

        public JsonEncodedText Status { get; }

        public JsonEncodedText Detail { get; }

        public JsonEncodedText Instance { get; }

        public JsonEncodedText Errors { get; }

        /// <summary>The type ProblemHttpResult fills in, for every status of an error.</summary>
        public JsonEncodedText?[] DefaultTypes { get; }

        public static Layout? Of(JsonSerializerOptions options) =>
            !options.NumberHandling.HasFlag(JsonNumberHandling.WriteAsString)
            && options.ReferenceHandler is null
            && options.MaxDepth is 0 or 64
            && !options.Converters.Any(converter => Array.Exists(_memberTypes, converter.CanConvert))
            && HasMembers(options, typeof(ProblemDetails), "type", "title", "status", "detail", "instance")
            && HasMembers(options, typeof(HttpValidationProblemDetails), "type", "title", "status", "detail", "instance", "errors")
                ? new(options)
                : null;

        private JsonEncodedText Encode(string text) => JsonEncodedText.Encode(text, Options.Encoder);
    }

    // The members in this order, then the extension data, each written as its type is by default. A resolver without the type, as
    // in a native AOT app, leaves the problem to ASP.NET.
    private static bool HasMembers(JsonSerializerOptions options, Type problem, params string[] names) =>
        options.TryGetTypeInfo(problem, out JsonTypeInfo? type)
        && type.Kind == JsonTypeInfoKind.Object
        && type.PolymorphismOptions is null
        && type.NumberHandling is null
        && type.Properties.Count == names.Length + 1
        && type.Properties[^1].IsExtensionData
        && type.Properties.Take(names.Length).Select(member => member.Name).SequenceEqual(names)
        && type.Properties.Zip(type.Properties.Skip(1)).All(pair => pair.First.Order <= pair.Second.Order)
        && type.Properties.All(member => member.CustomConverter is null && member.NumberHandling is null);

    private static (string? Type, string? Title) Default(int status)
    {
        ProblemDetails problem = TypedResults.Problem(statusCode: status).ProblemDetails;
        return (problem.Type, problem.Title);
    }
}
