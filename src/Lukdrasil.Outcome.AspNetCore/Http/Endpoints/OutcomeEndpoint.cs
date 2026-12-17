using System.Reflection;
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
        if (Handler(endpoint) is not { } method || ResultType(method.ReturnType) is not { } declared)
        {
            return;
        }

        CheckJson(declared, endpoint);
        Describe(declared, method, endpoint);
        Type? valueType = ValueType(declared);
        endpoint.FilterFactories.Add((context, next) =>
        {
            // Looked up once for the endpoint, as the value is written for every request.
            JsonTypeInfo? value = valueType is null || valueType == typeof(Unit) || typeof(IResult).IsAssignableFrom(valueType)
                ? null
                : context.ApplicationServices.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions.GetTypeInfo(valueType);
            return async invocation => await next(invocation).ConfigureAwait(false) switch
            {
                IOutcome outcome => new FilteredAnswer(outcome, value),
                Error error => error.ToHttpResult(),
                var other => other,
            };
        });
    }

    // What ASP.NET infers from the declared type says the result itself is the body. It is added when the request delegate is made, after the
    // conventions, so this runs as the last one.
    public static void RemoveResultAsBody(EndpointBuilder endpoint)
    {
        if (Handler(endpoint) is not { } method || ResultType(method.ReturnType) is not { } declared)
        {
            return;
        }

        for (int i = endpoint.Metadata.Count - 1; i >= 0; i--)
        {
            if (endpoint.Metadata[i] is IProducesResponseTypeMetadata produces && produces.Type == declared)
            {
                endpoint.Metadata.RemoveAt(i);
            }
        }
    }

    private static MethodInfo? Handler(EndpointBuilder endpoint) => endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault();

    // Result, Result<T> or an error, also of a Task or a ValueTask.
    private static Type? ResultType(Type returned)
    {
        if (returned.IsGenericType && returned.GetGenericTypeDefinition() is { } awaited && (awaited == typeof(Task<>) || awaited == typeof(ValueTask<>)))
        {
            returned = returned.GetGenericArguments()[0];
        }

        return returned == typeof(Result) || (returned.IsGenericType && returned.GetGenericTypeDefinition() == typeof(Result<>))
            || typeof(Error).IsAssignableFrom(returned)
            ? returned
            : null;
    }

    // Null for an error, which has no value.
    private static Type? ValueType(Type declared) =>
        declared == typeof(Result) ? typeof(Unit)
        : declared.IsGenericType && declared.GetGenericTypeDefinition() == typeof(Result<>) ? declared.GetGenericArguments()[0]
        : null;

    private static void Describe(Type declared, MethodInfo method, EndpointBuilder endpoint)
    {
        if (ValueType(declared) is { } value)
        {
            EndpointDescription.Describe(value, method, endpoint);
        }
        else
        {
            EndpointDescription.DescribeProblem(endpoint);
        }
    }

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
