using BenchmarkDotNet.Attributes;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome.Benchmarks;

// The request delegate of an endpoint that returns a result, from the handler to the written response, without the server around it.
[MemoryDiagnoser]
public class EndpointBenchmarks
{
    private static readonly User _ada = new(1, "Ada");
    private static readonly Error _notFound = Error.NotFound("USER.NOT_FOUND", "No such user.");

    private WebApplication _app = null!;
    private readonly Dictionary<string, (RequestDelegate Run, HttpContext Context)> _endpoints = [];

    [GlobalSetup]
    public void Setup()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        _app = builder.Build();
#if BASELINE
        IEndpointRouteBuilder api = _app.MapGroup("");
#else
        IEndpointRouteBuilder api = _app.MapGroup("").WithOutcome();
#endif
        api.MapGet("/value", Result<User> () => _ada);
        api.MapGet("/not-found", Result<User> () => _notFound);
        api.MapGet("/unit", Result () => Result.Success());
        api.MapGet("/number", Result<int> () => 42);
        api.MapGet("/error", Error () => _notFound);
        api.MapGet("/async", async Task<Result<User>> () =>
        {
            await Task.Yield();
            return _ada;
        });

        foreach (RouteEndpoint endpoint in ((IEndpointRouteBuilder)_app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>())
        {
            DefaultHttpContext context = new() { RequestServices = _app.Services };
            context.Response.Body = Stream.Null;
            context.SetEndpoint(endpoint);
            _endpoints[endpoint.RoutePattern.RawText!] = (endpoint.RequestDelegate!, context);
        }
    }

    [GlobalCleanup]
    public ValueTask Cleanup() => _app.DisposeAsync();

    [Benchmark(Baseline = true)]
    public Task Value() => Run("/value");

    [Benchmark]
    public Task NotFound() => Run("/not-found");

    [Benchmark]
    public Task Unit() => Run("/unit");

    [Benchmark]
    public Task Number() => Run("/number");

    [Benchmark]
    public Task ErrorOnly() => Run("/error");

    [Benchmark]
    public Task ValueAsync() => Run("/async");

    private Task Run(string route)
    {
        (RequestDelegate run, HttpContext context) = _endpoints[route];
        return run(context);
    }

    public sealed record User(int Id, string Name);
}
