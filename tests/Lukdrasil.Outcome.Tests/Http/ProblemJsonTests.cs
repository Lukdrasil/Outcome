using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Lukdrasil.Outcome.Tests;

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

    [Fact]
    public async Task A_value_that_fails_to_serialize_leaves_the_body_as_ASP_NET_leaves_it()
    {
        Action<ErrorMappingOptions> mapping = o => o.CustomizeProblem<Error>((_, p) => p.Extensions["broken"] = new Broken());

        var ours = await Failing(services => { });
        var aspNet = await Failing(services => services.AddSingleton<IProblemDetailsService, Declining>());

        Assert.Equal(aspNet, ours);
        Assert.Equal("", ours);

        async Task<string> Failing(Action<IServiceCollection> configure)
        {
            ServiceCollection services = new();
            services.AddLogging();
            services.Configure(mapping);
            configure(services);
            DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
            using MemoryStream body = new();
            context.Response.Body = body;
            await Assert.ThrowsAsync<InvalidOperationException>(() => ((IResult)(Result<int>)TestApp.UserNotFound).ExecuteAsync(context));
            await context.Response.BodyWriter.FlushAsync();
            return Encoding.UTF8.GetString(body.ToArray());
        }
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
        await ((IResult)(Result<int>)error).ExecuteAsync(context);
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
