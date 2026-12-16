using System.Collections.Concurrent;
using System.Collections.Frozen;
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
    private static readonly ConcurrentDictionary<Type, (Type StatedOn, int Fallback)> _stated = new();

    // The status when no rule decides and no type states one. Error is in it, so every error finds one.
    private static readonly FrozenDictionary<Type, int> _builtIn = new Dictionary<Type, int>
    {
        [typeof(InvalidError)] = StatusCodes.Status400BadRequest,
        [typeof(UnprocessableError)] = StatusCodes.Status422UnprocessableEntity,
        [typeof(UnauthorizedError)] = StatusCodes.Status401Unauthorized,
        [typeof(ForbiddenError)] = StatusCodes.Status403Forbidden,
        [typeof(NotFoundError)] = StatusCodes.Status404NotFound,
        [typeof(ConflictError)] = StatusCodes.Status409Conflict,
        [typeof(LockedError)] = StatusCodes.Status423Locked,
        [typeof(RateLimitError)] = StatusCodes.Status429TooManyRequests,
        [typeof(UnavailableError)] = StatusCodes.Status503ServiceUnavailable,
        [typeof(UpstreamError)] = StatusCodes.Status502BadGateway,
        [typeof(Error)] = StatusCodes.Status500InternalServerError,
    }.ToFrozenDictionary();

    private readonly List<ErrorMappingOptions> _closestFirst;

    private ErrorMapping(IServiceProvider services, IReadOnlyList<ErrorMappingOptions> fromGroupToEndpoint)
    {
        _closestFirst = new(fromGroupToEndpoint.Count + 1);
        for (int i = fromGroupToEndpoint.Count - 1; i >= 0; i--)
        {
            _closestFirst.Add(fromGroupToEndpoint[i]);
        }

        if (services.GetService<IOptions<ErrorMappingOptions>>() is { } application)
        {
            _closestFirst.Add(application.Value);
        }
    }

    public static ErrorMapping Of(HttpContext httpContext) =>
        new(httpContext.RequestServices, httpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<ErrorMappingOptions>() ?? []);

    public static ErrorMapping Of(EndpointBuilder endpoint) =>
        new(endpoint.ApplicationServices, [.. endpoint.Metadata.OfType<ErrorMappingOptions>()]);

    // The first rule VeryTypeActions would find, without building its list.
    public int StatusOf(AnsweredError error)
    {
        foreach (Error asked in error.OriginalFirst)
        {
            foreach (ErrorMappingOptions level in _closestFirst)
            {
                for (int i = level.Statuses.Count - 1; i >= 0; i--)
                {
                    if (level.Statuses[i].ErrorType == asked.GetType())
                    {
                        return level.Statuses[i].Action;
                    }
                }
            }
        }

        return StatusOf(error.Public.GetType());
    }

    public int StatusOf(Type errorType)
    {
        // The closest type that states its status. A rule for the types up to it is stronger, a rule for its kind is weaker.
        (Type statedOn, int fallback) = _stated.GetOrAdd(errorType, StatedOn);

        // The first rule of RulesFor that passes, without building its list: the very type on any level, then on the closest level the
        // most derived kind, and the last call for it.
        foreach (ErrorMappingOptions level in _closestFirst)
        {
            for (int i = level.Statuses.Count - 1; i >= 0; i--)
            {
                if (level.Statuses[i].ErrorType == errorType)
                {
                    return level.Statuses[i].Action;
                }
            }
        }

        foreach (ErrorMappingOptions level in _closestFirst)
        {
            Rule<int>? strongest = null;
            int strongestDepth = -1;
            for (int i = level.Statuses.Count - 1; i >= 0; i--)
            {
                Rule<int> rule = level.Statuses[i];
                if (rule.ErrorType.IsAssignableFrom(errorType) && statedOn.IsAssignableFrom(rule.ErrorType) && Depth(rule.ErrorType) > strongestDepth)
                {
                    strongest = rule;
                    strongestDepth = Depth(rule.ErrorType);
                }
            }

            if (strongest is { } found)
            {
                return found.Action;
            }
        }

        return fallback;
    }

    /// <summary>The response of the strongest handler that has one.</summary>
    public IResult? Handle(AnsweredError error, HttpContext httpContext)
    {
        if (!HasAny(o => o.Handlers))
        {
            return null;
        }

        foreach ((Error asked, Func<Error, HttpContext, IResult?> handler) in ActionsFor(error, o => o.Handlers))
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
        if (!HasAny(o => o.ProblemChanges))
        {
            return;
        }

        List<(Error Error, Action<Error, ProblemDetails> Change)> changes = ActionsFor(error, o => o.ProblemChanges);
        for (int i = changes.Count - 1; i >= 0; i--)
        {
            changes[i].Change(changes[i].Error, problem);
        }
    }

    // A rule for a whole kind must not see what an error hides; only a rule for that very type knows about it.
    private List<(Error Error, T Action)> ActionsFor<T>(AnsweredError error, Func<ErrorMappingOptions, List<Rule<T>>> rules)
    {
        List<(Error Error, T Action)> actions = VeryTypeActions(error, rules);
        Type publicType = error.Public.GetType();
        foreach (Rule<T> rule in RulesFor(publicType, rules))
        {
            if (rule.ErrorType != publicType)
            {
                actions.Add((error.Public, rule.Action));
            }
        }

        return actions;
    }

    // The rules for the very types of the original and its public errors, in the order of RulesFor. Kept apart from it, so an error does
    // not order the rules of its kinds for each of its public errors.
    private List<(Error Error, T Action)> VeryTypeActions<T>(AnsweredError error, Func<ErrorMappingOptions, List<Rule<T>>> rules)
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

    // Strongest first: the very type on any level, then the closest level, on it the most derived type, and the last call for it.
    private List<Rule<T>> RulesFor<T>(Type errorType, Func<ErrorMappingOptions, List<Rule<T>>> rules)
    {
        List<Rule<T>> strongest = [];
        int veryTypes = 0;
        foreach (ErrorMappingOptions level in _closestFirst)
        {
            int levelStart = strongest.Count;
            List<Rule<T>> all = rules(level);
            for (int i = all.Count - 1; i >= 0; i--)
            {
                Rule<T> rule = all[i];
                if (rule.ErrorType == errorType)
                {
                    // After the rules for the very type of the closer levels, before every rule for a kind.
                    strongest.Insert(veryTypes++, rule);
                    levelStart++;
                }
                else if (rule.ErrorType.IsAssignableFrom(errorType))
                {
                    // After the rules of the level for a type as derived or more, so a later call stays before an earlier one.
                    int at = strongest.Count;
                    while (at > levelStart && Depth(strongest[at - 1].ErrorType) < Depth(rule.ErrorType))
                    {
                        at--;
                    }

                    strongest.Insert(at, rule);
                }
            }
        }

        return strongest;
    }

    private bool HasAny<T>(Func<ErrorMappingOptions, List<Rule<T>>> rules)
    {
        foreach (ErrorMappingOptions level in _closestFirst)
        {
            if (rules(level).Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    // The fallback is the stated status, or without one the built-in status of the closest built-in type.
    private static (Type StatedOn, int Fallback) StatedOn(Type errorType)
    {
        Type statedOn = errorType;
        ErrorStatusAttribute? stated;
        while ((stated = statedOn.GetCustomAttribute<ErrorStatusAttribute>(inherit: false)) is null && statedOn != typeof(Error))
        {
            statedOn = statedOn.BaseType!;
        }

        Type builtIn = errorType;
        int status;
        while (!_builtIn.TryGetValue(builtIn, out status))
        {
            builtIn = builtIn.BaseType!;
        }

        return (statedOn, stated?.StatusCode ?? status);
    }

    private static int Depth(Type type) => type.BaseType is { } parent ? Depth(parent) + 1 : 0;
}
