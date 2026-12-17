using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome.AspNetCore.NoReflectionTests;

public sealed class JsonContextTests
{
    [Fact]
    public void The_switch_is_off()
    {
        Assert.False(System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault);
    }

    [Fact]
    public void An_endpoint_whose_result_the_json_context_lacks_names_the_missing_line()
    {
        WebApplication app = App(WithoutResults.Default);
        app.MapGroup("").WithOutcome().MapGet("/x", Result<User> () => new User(1, "Ada"));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(app));

        Assert.Contains("[JsonSerializable(typeof(Result<User>))]", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_line_names_the_result_inside_a_task()
    {
        WebApplication app = App(WithoutResults.Default);
        app.MapGroup("").WithOutcome().MapGet("/x", () => Task.FromResult(Result.Success<IReadOnlyList<User>>([])));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(app));

        Assert.Contains("[JsonSerializable(typeof(Result<IReadOnlyList<User>>))]", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_line_names_built_in_types_by_their_csharp_keyword()
    {
        WebApplication app = App(WithoutResults.Default);
        app.MapGroup("").WithOutcome().MapGet("/x", Result<IReadOnlyDictionary<string, int?[]>> () => new Dictionary<string, int?[]>());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(app));

        Assert.Contains("[JsonSerializable(typeof(Result<IReadOnlyDictionary<string, int?[]>>))]", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void With_the_line_the_endpoint_is_built()
    {
        WebApplication app = App(WithResults.Default);
        app.MapGroup("").WithOutcome().MapGet("/x", Result<User> () => new User(1, "Ada"));

        Assert.Single(Build(app));
    }

    private static WebApplication App(JsonSerializerContext context)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddProblemDetails();
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, context));
        return builder.Build();
    }

    private static List<Microsoft.AspNetCore.Http.Endpoint> Build(WebApplication app) =>
        [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)];
}

public sealed record User(int Id, string Name);

[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(IReadOnlyList<User>))]
internal sealed partial class WithoutResults : JsonSerializerContext;

[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(Result<User>))]
internal sealed partial class WithResults : JsonSerializerContext;
