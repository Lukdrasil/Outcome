using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Lukdrasil.Outcome;

// Makes an endpoint that returns a result answer with it. Runs before the request delegate is made, so the filter is part of it.
internal static class OutcomeEndpoint
{
    public static void Answer(EndpointBuilder endpoint)
    {
        if (Declared(endpoint) is not { } declared)
        {
            return;
        }

        CheckJson(declared.Result, endpoint);
        if (declared.Value is { } valueType)
        {
            EndpointDescription.Describe(valueType, declared.Handler, endpoint);
        }
        else
        {
            EndpointDescription.DescribeProblem(endpoint);
        }

        endpoint.FilterFactories.Add((context, next) =>
        {
            // Looked up once for the endpoint, as the value is written for every request.
            JsonTypeInfo? valueInfo = declared.Value is null || declared.Value == typeof(Unit) || typeof(IResult).IsAssignableFrom(declared.Value)
                ? null
                : context.ApplicationServices.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions.GetTypeInfo(declared.Value);
            bool noValue = declared.Value == typeof(Unit);
            return [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
                async ValueTask<object?> (EndpointFilterInvocationContext invocation) => await next(invocation).ConfigureAwait(false) switch
                {
                    IOutcome { IsSuccess: true } when noValue => TypedResults.NoContent(),
                    IOutcome outcome => new FilteredAnswer(outcome, valueInfo),
                    Error error => error.ToHttpResult(),
                    var other => other,
                };
        });
    }

    // What ASP.NET infers from the declared type says the result itself is the body. It is added when the request delegate is made, after the
    // conventions, so this runs as the last one.
    public static void RemoveResultAsBody(EndpointBuilder endpoint)
    {
        if (Declared(endpoint) is not { } declared)
        {
            return;
        }

        for (int i = endpoint.Metadata.Count - 1; i >= 0; i--)
        {
            if (endpoint.Metadata[i] is IProducesResponseTypeMetadata produces && produces.Type == declared.Result)
            {
                endpoint.Metadata.RemoveAt(i);
            }
        }
    }

    // The result the handler of the endpoint declares: Result, Result<T> or an error, also of a Task or a ValueTask. Null for anything else.
    private static Declaration? Declared(EndpointBuilder endpoint)
    {
        if (endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault() is not { } handler)
        {
            return null;
        }

        Type returned = handler.ReturnType;
        if (returned.IsGenericType && returned.GetGenericTypeDefinition() is { } awaited && (awaited == typeof(Task<>) || awaited == typeof(ValueTask<>)))
        {
            returned = returned.GetGenericArguments()[0];
        }

        return returned == typeof(Result) ? new(handler, returned, typeof(Unit))
            : returned.IsGenericType && returned.GetGenericTypeDefinition() == typeof(Result<>) ? new(handler, returned, returned.GetGenericArguments()[0])
            : typeof(Error).IsAssignableFrom(returned) ? new(handler, returned, null)
            : null;
    }

    // Value: the type of the value, Unit for Result, null for an error.
    private readonly record struct Declaration(MethodInfo Handler, Type Result, Type? Value);

    // Under native AOT the generated endpoint code asks the JSON options for the declared type when it is built, although the filter
    // answers. It would fail there without saying what to do.
    private static void CheckJson(Type declared, EndpointBuilder endpoint)
    {
        if (!JsonSerializer.IsReflectionEnabledByDefault &&
            endpoint.ApplicationServices.GetService<IOptions<HttpJsonOptions>>()?.Value.SerializerOptions.TryGetTypeInfo(declared, out _) == false)
        {
            string name = CSharpName(declared);
            throw new InvalidOperationException(
                $"The endpoint {endpoint.DisplayName} returns {name}. Native AOT needs the JSON options to know it: "
                + $"add [JsonSerializable(typeof({name}))] to your JsonSerializerContext.");
        }
    }

    private static string CSharpName(Type type)
    {
        if (Keyword(type) is { } keyword)
        {
            return keyword;
        }

        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return $"{CSharpName(underlying)}?";
        }

        if (type.IsArray)
        {
            return $"{CSharpName(type.GetElementType()!)}[{new string(',', type.GetArrayRank() - 1)}]";
        }

        string name = type.Name;
        int tick = name.IndexOf('`', StringComparison.Ordinal);
        if (tick > 0)
        {
            name = $"{name[..tick]}<{string.Join(", ", type.GetGenericArguments().Select(CSharpName))}>";
        }

        return type.IsNested ? $"{CSharpName(type.DeclaringType!)}.{name}" : name;
    }

    private static string? Keyword(Type type) =>
        type == typeof(string) ? "string"
        : type == typeof(object) ? "object"
        : type == typeof(bool) ? "bool"
        : type == typeof(char) ? "char"
        : type == typeof(byte) ? "byte"
        : type == typeof(sbyte) ? "sbyte"
        : type == typeof(short) ? "short"
        : type == typeof(ushort) ? "ushort"
        : type == typeof(int) ? "int"
        : type == typeof(uint) ? "uint"
        : type == typeof(long) ? "long"
        : type == typeof(ulong) ? "ulong"
        : type == typeof(nint) ? "nint"
        : type == typeof(nuint) ? "nuint"
        : type == typeof(float) ? "float"
        : type == typeof(double) ? "double"
        : type == typeof(decimal) ? "decimal"
        : null;
}
