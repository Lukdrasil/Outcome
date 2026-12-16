using System.Collections.Concurrent;
using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lukdrasil.Outcome;

// The mapping in force at one endpoint: its own, that of its groups and that of the application. Everything about which rule wins is here;
// ErrorMappingOptions only holds the rules.
internal sealed class ErrorMapping
{
    // Error types are few and live as long as the application.
    private static readonly ConcurrentDictionary<Type, (Type StatedOn, ErrorStatusAttribute? Stated)> _stated = new();

    private readonly List<ErrorMappingOptions> _closestFirst;

    private ErrorMapping(IServiceProvider services, IEnumerable<ErrorMappingOptions> fromGroupToEndpoint)
    {
        _closestFirst = [.. fromGroupToEndpoint.Reverse()];
        if (services.GetService<IOptions<ErrorMappingOptions>>() is { } application)
        {
            _closestFirst.Add(application.Value);
        }

        _closestFirst.Add(ErrorMappingOptions.Default);
    }

    public static ErrorMapping Of(HttpContext httpContext) =>
        new(httpContext.RequestServices, httpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<ErrorMappingOptions>() ?? []);

    public static ErrorMapping Of(EndpointBuilder endpoint) =>
        new(endpoint.ApplicationServices, endpoint.Metadata.OfType<ErrorMappingOptions>());

    public int StatusOf(AnsweredError error) =>
        ForVeryTypes(error, o => o.Statuses) is [(_, int status), ..] ? status : StatusOf(error.Public.GetType());

    public int StatusOf(Type errorType)
    {
        // The closest type that states its status. A rule for the types up to it is stronger, a rule for its kind is weaker.
        (Type statedOn, ErrorStatusAttribute? stated) = _stated.GetOrAdd(errorType, StatedOn);
        Rule<int> strongest = StrongestFirst(errorType, o => o.Statuses)[0];
        return stated is null || statedOn.IsAssignableFrom(strongest.ErrorType) ? strongest.Action : stated.StatusCode;
    }

    /// <summary>The response of the strongest handler that has one.</summary>
    public IResult? Handle(AnsweredError error, HttpContext httpContext)
    {
        foreach ((Error asked, Func<Error, HttpContext, IResult?> handler) in StrongestFirst(error, o => o.Handlers))
        {
            if (handler(asked, httpContext) is { } answer)
            {
                return answer;
            }
        }

        return null;
    }

    /// <summary>Makes every change of the problem. The strongest one is the last, so it has the last word.</summary>
    public void Customize(AnsweredError error, ProblemDetails problem)
    {
        List<(Error Error, Action<Error, ProblemDetails> Change)> changes = StrongestFirst(error, o => o.ProblemChanges);
        for (int i = changes.Count - 1; i >= 0; i--)
        {
            changes[i].Change(changes[i].Error, problem);
        }
    }

    // A rule for a whole kind must not see what an error hides; only a rule for that very type knows about it.
    private List<(Error Error, T Action)> StrongestFirst<T>(AnsweredError error, Func<ErrorMappingOptions, List<Rule<T>>> rules)
    {
        List<(Error Error, T Action)> strongest = ForVeryTypes(error, rules);
        Type publicType = error.Public.GetType();
        foreach (Rule<T> rule in StrongestFirst(publicType, rules))
        {
            if (rule.ErrorType != publicType)
            {
                strongest.Add((error.Public, rule.Action));
            }
        }

        return strongest;
    }

    private List<(Error Error, T Action)> ForVeryTypes<T>(AnsweredError error, Func<ErrorMappingOptions, List<Rule<T>>> rules)
    {
        List<(Error Error, T Action)> found = [];
        foreach (Error asked in error.OriginalFirst)
        {
            foreach (ErrorMappingOptions level in _closestFirst)
            {
                List<Rule<T>> all = rules(level);
                for (int i = all.Count - 1; i >= 0; i--)
                {
                    if (all[i].ErrorType == asked.GetType())
                    {
                        found.Add((asked, all[i].Action));
                    }
                }
            }
        }

        return found;
    }

    // The order of the rules: the very type on any level, then the closest level, on it the most derived type, and the last call for it.
    private List<Rule<T>> StrongestFirst<T>(Type errorType, Func<ErrorMappingOptions, List<Rule<T>>> rules)
    {
        List<Rule<T>> veryType = [];
        List<Rule<T>> kinds = [];
        foreach (ErrorMappingOptions level in _closestFirst)
        {
            int levelStart = kinds.Count;
            List<Rule<T>> all = rules(level);
            for (int i = all.Count - 1; i >= 0; i--)
            {
                Rule<T> rule = all[i];
                if (rule.ErrorType == errorType)
                {
                    veryType.Add(rule);
                }
                else if (rule.ErrorType.IsAssignableFrom(errorType))
                {
                    // After the rules of the level for a type as derived or more, so a later call stays before an earlier one.
                    int at = kinds.Count;
                    while (at > levelStart && Depth(kinds[at - 1].ErrorType) < Depth(rule.ErrorType))
                    {
                        at--;
                    }

                    kinds.Insert(at, rule);
                }
            }
        }

        veryType.AddRange(kinds);
        return veryType;
    }

    private static (Type StatedOn, ErrorStatusAttribute? Stated) StatedOn(Type errorType)
    {
        Type statedOn = errorType;
        ErrorStatusAttribute? stated;
        while ((stated = statedOn.GetCustomAttribute<ErrorStatusAttribute>(inherit: false)) is null && statedOn != typeof(Error))
        {
            statedOn = statedOn.BaseType!;
        }

        return (statedOn, stated);
    }

    private static int Depth(Type type) => type.BaseType is { } parent ? Depth(parent) + 1 : 0;
}
