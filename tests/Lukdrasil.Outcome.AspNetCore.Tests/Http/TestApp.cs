using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

// Runs an application in memory and answers one request.
internal static class TestApp
{
    public static readonly Error UserNotFound = Error.NotFound("USER.NOT_FOUND", "No such user.");

    public sealed class LogSink : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add($"{logLevel}: {formatter(state, exception)}");
            }
        }

        public void Dispose()
        {
        }
    }

    // The endpoints are mapped into a group with WithOutcome(), as an application does once.
    public static async Task<(HttpStatusCode Status, string Body, LogSink Log)> Send(
        Action<IEndpointRouteBuilder> map, string url = "/x", HttpMethod? method = null, Action<ErrorMappingOptions>? application = null)
    {
        LogSink log = new();
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Debug).AddProvider(log);
        builder.Services.AddOpenApi();
        builder.Services.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
        if (application is not null)
        {
            builder.Services.Configure(application);
        }

        await using WebApplication app = builder.Build();
        app.MapOpenApi();
        map(app.MapGroup("").WithOutcome());
        await app.StartAsync();
        using HttpRequestMessage request = new(method ?? HttpMethod.Get, url);
        using HttpResponseMessage response = await app.GetTestClient().SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), log);
    }

    public static Task<(HttpStatusCode Status, string Body, LogSink Log)> Get(Delegate handler, Action<ErrorMappingOptions>? configure = null) =>
        Send(app => (configure is null ? app : app.MapGroup("").WithErrorMapping(configure)).MapGet("/x", handler));

    public static JsonElement Json(string body) => JsonSerializer.Deserialize<JsonElement>(body);
}
