using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

// The library writes a problem itself. ASP.NET writes it when an IProblemDetailsService declines, and the bytes must be the same.
public sealed class ProblemJsonTests
{
    private static readonly (string Name, Error Error)[] _errors =
    [
        ("data", Error.NotFound("USER.NOT_FOUND", "\u00DCn\u00EFcode <b>&'\"\u2028")
            .With("limit", 5)
            .With("Nested", new Dictionary<string, object?> { ["a"] = new[] { 1, 2 }, ["b"] = null })
            .With("none", null)
            .With("when", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero))
            .With("price", 1.5m)),
        ("fields", Error.Validation([new("name", "Required.", "NAME.REQUIRED"), new("name", "Too short."), new("Age", "Must be positive.")])),
        ("fields without codes", Error.Validation([new("Name", "Required.")])),
        ("failure", Error.Failure("DB.DOWN", "db01.internal refused")),
        ("no code", Error.Locked("", "Locked by Ada.")),
    ];

    // Settings that change how the members of a problem are written leave it to ASP.NET.
    [Theory]
    [InlineData("default", true)]
    [InlineData("other names, indented, relaxed", true)]
    [InlineData("numbers as strings", false)]
    [InlineData("references preserved", false)]
    [InlineData("a string converter", false)]
    [InlineData("an object converter", false)]
    [InlineData("a polymorphic problem", false)]
    [InlineData("a polymorphic validation problem", false)]
    [InlineData("problem numbers as strings", false)]
    [InlineData("validation problem numbers as strings", false)]
    [InlineData("members reordered", false)]
    [InlineData("another maximum depth", false)]
    [InlineData("the default maximum depth stated", true)]
    [InlineData("a source-generated context", true)]
    public async Task The_problem_is_written_as_ASP_NET_writes_it(string settings, bool byTheLibrary)
    {
        Action<HttpJsonOptions> json = o =>
        {
            JsonSerializerOptions options = o.SerializerOptions;
            switch (settings)
            {
                case "other names, indented, relaxed":
                    options.PropertyNamingPolicy = null;
                    options.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
                    options.WriteIndented = true;
                    options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
                    options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                    break;
                case "numbers as strings":
                    options.NumberHandling = JsonNumberHandling.WriteAsString;
                    break;
                case "references preserved":
                    options.ReferenceHandler = ReferenceHandler.Preserve;
                    break;
                case "a string converter":
                    options.Converters.Add(new Shouting());
                    break;
                case "an object converter":
                    options.Converters.Add(new Hiding());
                    break;
                case "a polymorphic problem":
                    options.TypeInfoResolver = options.TypeInfoResolver!.WithAddedModifier(type =>
                    {
                        if (type.Type == typeof(ProblemDetails))
                        {
                            type.PolymorphismOptions = new()
                            {
                                DerivedTypes = { new(typeof(ProblemDetails), "problem"), new(typeof(HttpValidationProblemDetails), "validation") },
                            };
                        }
                    });
                    break;
                case "a polymorphic validation problem":
                    options.TypeInfoResolver = options.TypeInfoResolver!.WithAddedModifier(type =>
                    {
                        if (type.Type == typeof(HttpValidationProblemDetails))
                        {
                            type.PolymorphismOptions = new() { DerivedTypes = { new(typeof(HttpValidationProblemDetails), "validation") } };
                        }
                    });
                    break;
                case "problem numbers as strings":
                    options.TypeInfoResolver = options.TypeInfoResolver!.WithAddedModifier(type =>
                    {
                        if (type.Type == typeof(ProblemDetails))
                        {
                            type.NumberHandling = JsonNumberHandling.WriteAsString;
                        }
                    });
                    break;
                case "validation problem numbers as strings":
                    options.TypeInfoResolver = options.TypeInfoResolver!.WithAddedModifier(type =>
                    {
                        if (type.Type == typeof(HttpValidationProblemDetails))
                        {
                            type.NumberHandling = JsonNumberHandling.WriteAsString;
                        }
                    });
                    break;
                case "members reordered":
                    options.TypeInfoResolver = options.TypeInfoResolver!.WithAddedModifier(type =>
                    {
                        if (type.Type.IsAssignableTo(typeof(ProblemDetails)))
                        {
                            type.Properties.First(member => member.Name == "status").Order = -10;
                        }
                    });
                    break;
                case "another maximum depth":
                    options.MaxDepth = 32;
                    break;
                case "the default maximum depth stated":
                    options.MaxDepth = 64;
                    break;
                case "a source-generated context":
                    options.TypeInfoResolverChain.Insert(0, ProblemJson.Default);
                    break;
            }
        };
        // Empties what the library fills in, so ASP.NET's defaults show, and sets what it leaves out.
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<LockedError>((_, p) => (p.Title, p.Instance, p.Type) = (null, "/orders/1", null));

        foreach ((string name, Error error) in _errors)
        {
            var ours = await Answer(error, json, mapping, services => { });
            var aspNet = await Answer(error, json, mapping, services => services.AddSingleton<IProblemDetailsService, Declining>());

            Assert.Equal((name, aspNet.Response), (name, ours.Response));
            Assert.Equal((name, !byTheLibrary), (name, ours.Log.Lines.Exists(line => line.Contains("Writing value of type"))));
        }
    }

    // The library fills the dictionary ASP.NET makes for a validation problem, so it must stay one the writer and a customizer expect.
    [Fact]
    public void A_validation_problem_starts_with_an_ordinal_dictionary_of_errors()
    {
        var errors = Assert.IsType<Dictionary<string, string[]>>(new HttpValidationProblemDetails().Errors);

        Assert.Same(StringComparer.Ordinal, errors.Comparer);
    }

    [Fact]
    public async Task Field_errors_set_to_null_are_written_as_ASP_NET_writes_them()
    {
        Error error = Error.Validation([new("name", "Required.")]);
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<Error>((_, p) => ((HttpValidationProblemDetails)p).Errors = null!);

        var ours = await Answer(error, _ => { }, mapping, services => { });
        var aspNet = await Answer(error, _ => { }, mapping, services => services.AddSingleton<IProblemDetailsService, Declining>());

        Assert.Equal(aspNet.Response, ours.Response);
    }

    [Fact]
    public async Task Data_set_to_null_is_written_as_no_data()
    {
        Error error = Error.NotFound("USER.NOT_FOUND", "User not found.").With("limit", 5);
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<Error>((_, p) => p.Extensions = null!);

        var ours = await Answer(error, _ => { }, mapping, services => { });
        var aspNet = await Answer(error, _ => { }, mapping, services => services.AddSingleton<IProblemDetailsService, Declining>());

        Assert.Equal(aspNet.Response, ours.Response);
        Assert.DoesNotContain(ours.Log.Lines, line => line.Contains("Writing value of type"));
    }

    [Fact]
    public async Task Field_codes_are_kept_when_the_data_is_set_to_null()
    {
        Error error = Error.Validation([new("name", "Required.", "NAME.REQUIRED")]);
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<Error>((_, p) => p.Extensions = null!);

        var ours = await Answer(error, _ => { }, mapping, services => { });
        var aspNet = await Answer(error, _ => { }, mapping, services => services.AddSingleton<IProblemDetailsService, Declining>());

        Assert.Equal(aspNet.Response, ours.Response);
        Assert.Contains("\"errorCodes\":{\"name\":[\"NAME.REQUIRED\"]}", ours.Response.Body);
    }

    [Fact]
    public async Task Field_errors_and_data_in_other_dictionaries_are_written_as_ASP_NET_writes_them()
    {
        Error error = Error.Validation([new("name", "Required.", "NAME.REQUIRED"), new("Age", "Must be positive.")]);
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<Error>((_, p) =>
        {
            var validation = (HttpValidationProblemDetails)p;
            validation.Errors = new SortedDictionary<string, string[]>(validation.Errors, StringComparer.Ordinal);
            p.Extensions = new SortedDictionary<string, object?>(p.Extensions, StringComparer.Ordinal) { ["limit"] = 5 };
        });

        var ours = await Answer(error, _ => { }, mapping, services => { });
        var aspNet = await Answer(error, _ => { }, mapping, services => services.AddSingleton<IProblemDetailsService, Declining>());

        Assert.Equal(aspNet.Response, ours.Response);
        Assert.DoesNotContain(ours.Log.Lines, line => line.Contains("Writing value of type"));
    }

    [Fact]
    public async Task A_problem_details_service_writes_the_problem()
    {
        var answer = await Answer(TestApp.UserNotFound, _ => { }, _ => { }, services => services.AddProblemDetails());

        Assert.Contains("\"traceId\":", answer.Response.Body);
    }

    [Fact]
    public async Task A_resolver_without_the_validation_problem_leaves_the_problem_to_ASP_NET()
    {
        var answer = await Answer(
            TestApp.UserNotFound, o => o.SerializerOptions.TypeInfoResolver = new WithoutValidationProblem(), _ => { }, services => { });

        Assert.Equal(StatusCodes.Status404NotFound, answer.Response.Status);
        Assert.Contains(answer.Log.Lines, line => line.Contains("Writing value of type"));
    }

    // The serializer commits what the writer holds, and a large problem outgrows the first buffer, so only a whole problem may reach the body.
    // ASP.NET commits the start of a problem that outgrows its first buffer.
    [Theory]
    [InlineData("alone", true)]
    [InlineData("after a date", true)]
    [InlineData("after 5 KB", false)]
    public async Task A_value_that_fails_to_serialize_leaves_the_body_empty(string place, bool asAspNet)
    {
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<Error>((_, p) =>
        {
            if (place == "after a date")
            {
                p.Extensions["when"] = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            }

            if (place == "after 5 KB")
            {
                p.Detail = new string('x', 5 * 1024);
            }

            p.Extensions["broken"] = new Broken();
        });

        var ours = await Committed(_ => { }, mapping, services => { });
        var aspNet = await Committed(_ => { }, mapping, services => services.AddSingleton<IProblemDetailsService, Declining>());

        Assert.Equal(asAspNet, aspNet == ours);
        Assert.Equal((nameof(InvalidOperationException), ""), ours);
    }

    // The library's writer neither checks the JSON nor allows more depth than the serializer's own writer.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(70, 1)]
    public async Task A_converter_that_writes_invalid_JSON_fails_as_under_ASP_NET(int depth, int values)
    {
        Action<HttpJsonOptions> json = o => o.SerializerOptions.Converters.Add(new Misbehaving(depth, values));
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<Error>((_, p) => p.Extensions["odd"] = new Odd());

        var ours = await Committed(json, mapping, services => { });
        var aspNet = await Committed(json, mapping, services => services.AddSingleton<IProblemDetailsService, Declining>());

        Assert.Equal(aspNet, ours);
    }

    // The failure, if any, and what reached the response body.
    private static async Task<(string? Failure, string Body)> Committed(
        Action<HttpJsonOptions> json, Action<ErrorMappingOptions> mapping, Action<IServiceCollection> configure)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.Configure(mapping);
        services.Configure(json);
        configure(services);
        DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
        using MemoryStream body = new();
        context.Response.Body = body;
        string? failure = null;
        try
        {
            await ((Result<int>)TestApp.UserNotFound).ToHttpResult().ExecuteAsync(context);
        }
        catch (Exception exception)
        {
            failure = exception.GetType().Name;
        }

        await context.Response.BodyWriter.FlushAsync();
        return (failure, Encoding.UTF8.GetString(body.ToArray()));
    }

    private static async Task<((int Status, string? ContentType, string Body) Response, TestApp.LogSink Log)> Answer(
        Error error, Action<HttpJsonOptions> json, Action<ErrorMappingOptions> mapping, Action<IServiceCollection> configure)
    {
        TestApp.LogSink log = new();
        ServiceCollection services = new();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Debug).AddProvider(log));
        services.Configure(mapping);
        services.Configure(json);

        configure(services);
        DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
        using MemoryStream body = new();
        context.Response.Body = body;
        await ((Result<int>)error).ToHttpResult().ExecuteAsync(context);
        return ((context.Response.StatusCode, context.Response.ContentType, Encoding.UTF8.GetString(body.ToArray())), log);
    }

    private sealed class Shouting : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToUpperInvariant());
    }

    private sealed class Hiding : JsonConverter<object>
    {
        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) => writer.WriteStringValue("hidden");
    }

    private sealed class WithoutValidationProblem : IJsonTypeInfoResolver
    {
        private readonly DefaultJsonTypeInfoResolver _resolver = new();

        public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options) =>
            type == typeof(HttpValidationProblemDetails) ? null : _resolver.GetTypeInfo(type, options);
    }

    private sealed class Odd;

    // Writes a value nested this deep, this many times.
    private sealed class Misbehaving(int depth, int values) : JsonConverter<Odd>
    {
        public override Odd Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, Odd value, JsonSerializerOptions options)
        {
            for (int i = 0; i < values; i++)
            {
                for (int level = 1; level < depth; level++)
                {
                    writer.WriteStartArray();
                }

                writer.WriteStringValue("odd");
                for (int level = 1; level < depth; level++)
                {
                    writer.WriteEndArray();
                }
            }
        }
    }

    private sealed class Broken
    {
        public int Value => throw new InvalidOperationException("Broken.");
    }

    private sealed class Declining : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context) => throw new NotSupportedException();

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => ValueTask.FromResult(false);
    }
}

// Declares the problems as the native AOT sample's context does.
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
internal sealed partial class ProblemJson : JsonSerializerContext;
