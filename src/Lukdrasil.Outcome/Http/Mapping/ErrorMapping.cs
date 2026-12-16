using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Reflection;
using System.Runtime.CompilerServices;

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
    // An endpoint and its metadata never change, so its mapping is built once.
    private static readonly ConditionalWeakTable<Endpoint, ErrorMapping> _ofEndpoint = [];

    // Neither do the options of an application. Its mapping serves every endpoint without a mapping of its own, and the requests outside
    // an endpoint, as in a middleware.
    private static readonly ConditionalWeakTable<IOptions<ErrorMappingOptions>, ErrorMapping> _ofApplication = [];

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

    // Error types are few and live as long as the application. One lock: each type is written once, and there is a mapping per endpoint.
    private readonly ConcurrentDictionary<Type, Ordered> _ordered = new(concurrencyLevel: 1, capacity: 4);
    private readonly Func<Type, Ordered> _order;

    private ErrorMapping(ErrorMappingOptions? application, IReadOnlyList<ErrorMappingOptions> fromGroupToEndpoint)
    {
        _order = Order;
        _closestFirst = new(fromGroupToEndpoint.Count + 1);
        for (int i = fromGroupToEndpoint.Count - 1; i >= 0; i--)
        {
            _closestFirst.Add(fromGroupToEndpoint[i]);
        }

        if (application is not null)
        {
            _closestFirst.Add(application);
        }
    }

    public static ErrorMapping Of(HttpContext httpContext)
    {
        if (httpContext.GetEndpoint() is not { } endpoint)
        {
            return OfApplication(httpContext.RequestServices);
        }

        if (!_ofEndpoint.TryGetValue(endpoint, out ErrorMapping? mapping))
        {
            IReadOnlyList<ErrorMappingOptions> levels = endpoint.Metadata.GetOrderedMetadata<ErrorMappingOptions>();
            mapping = levels.Count == 0 ? OfApplication(httpContext.RequestServices) : new(Application(httpContext.RequestServices), levels);
            _ofEndpoint.TryAdd(endpoint, mapping);
        }

        return mapping;
    }

    public static ErrorMapping Of(EndpointBuilder endpoint)
    {
        ErrorMappingOptions[] levels = [.. endpoint.Metadata.OfType<ErrorMappingOptions>()];
        return levels.Length == 0 ? OfApplication(endpoint.ApplicationServices) : new(Application(endpoint.ApplicationServices), levels);
    }

    private static ErrorMapping OfApplication(IServiceProvider services) =>
        services.GetService<IOptions<ErrorMappingOptions>>() is { } application
            ? _ofApplication.GetValue(application, static application => new(application.Value, []))
            : new(null, []);

    private static ErrorMappingOptions? Application(IServiceProvider services) => services.GetService<IOptions<ErrorMappingOptions>>()?.Value;

    public int StatusOf(AnsweredError error)
    {
        foreach (Error asked in error.OriginalFirst)
        {
            if (_ordered.GetOrAdd(asked.GetType(), _order).OwnStatus is { } own)
            {
                return own;
            }
        }

        return _ordered.GetOrAdd(error.Public.GetType(), _order).KindStatus;
    }

    public int StatusOf(Type errorType)
    {
        Ordered ordered = _ordered.GetOrAdd(errorType, _order);
        return ordered.OwnStatus ?? ordered.KindStatus;
    }

    /// <summary>The response of the strongest handler that has one.</summary>
    public IResult? Handle(AnsweredError error, HttpContext httpContext)
    {
        foreach (Error asked in error.OriginalFirst)
        {
            foreach (Func<Error, HttpContext, IResult?> handler in _ordered.GetOrAdd(asked.GetType(), _order).Handlers.Own)
            {
                if (handler(asked, httpContext) is { } answer)
                {
                    return answer;
                }
            }
        }

        // A rule for a whole kind must not see what an error hides; only a rule for that very type knows about it.
        foreach (Func<Error, HttpContext, IResult?> handler in _ordered.GetOrAdd(error.Public.GetType(), _order).Handlers.Kind)
        {
            if (handler(error.Public, httpContext) is { } answer)
            {
                return answer;
            }
        }

        return null;
    }

    /// <summary>Makes every change of the problem. The strongest one is the last, so it has the last word.</summary>
    public void Customize(AnsweredError error, ProblemDetails problem)
    {
        Action<Error, ProblemDetails>[] changes = _ordered.GetOrAdd(error.Public.GetType(), _order).Changes.Kind;
        for (int i = changes.Length - 1; i >= 0; i--)
        {
            changes[i](error.Public, problem);
        }

        for (int e = error.OriginalFirst.Length - 1; e >= 0; e--)
        {
            Error asked = error.OriginalFirst[e];
            changes = _ordered.GetOrAdd(asked.GetType(), _order).Changes.Own;
            for (int i = changes.Length - 1; i >= 0; i--)
            {
                changes[i](asked, problem);
            }
        }
    }

    // The rules for one error type, strongest first, apart for the very type and for its kinds.
    private sealed record Ordered(
        int? OwnStatus,
        int KindStatus,
        (Func<Error, HttpContext, IResult?>[] Own, Func<Error, HttpContext, IResult?>[] Kind) Handlers,
        (Action<Error, ProblemDetails>[] Own, Action<Error, ProblemDetails>[] Kind) Changes);

    private Ordered Order(Type errorType)
    {
        // The closest type that states its status. A rule for the types up to it is stronger, a rule for its kind is weaker.
        (Type statedOn, int fallback) = StatedOn(errorType);
        List<Rule<int>> statuses = RulesFor(errorType, o => o.Statuses);
        int at = statuses.FindIndex(rule => rule.ErrorType != errorType && statedOn.IsAssignableFrom(rule.ErrorType));
        return new(
            statuses is [{ } first, ..] && first.ErrorType == errorType ? first.Action : null,
            at < 0 ? fallback : statuses[at].Action,
            Split(RulesFor(errorType, o => o.Handlers)),
            Split(RulesFor(errorType, o => o.ProblemChanges)));

        (T[] Own, T[] Kind) Split<T>(List<Rule<T>> rules) =>
            ([.. rules.Where(rule => rule.ErrorType == errorType).Select(rule => rule.Action)],
             [.. rules.Where(rule => rule.ErrorType != errorType).Select(rule => rule.Action)]);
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

    // The fallback is the stated status, or without one the built-in status of the closest built-in type.
    private static (Type StatedOn, int Fallback) StatedOn(Type errorType)
    {
        Type statedOn = errorType;
        ErrorStatusAttribute? stated;
        while ((stated = statedOn.GetCustomAttribute<ErrorStatusAttribute>(inherit: false)) is null && statedOn != typeof(Error))
        {
            statedOn = statedOn.BaseType!;
        }

        // Checked here: reflection reports an exception of the constructor without naming the type.
        if (stated is { StatusCode: < 400 or > 599 })
        {
            throw new InvalidOperationException($"[ErrorStatus({stated.StatusCode})] on {statedOn} is not a status from 400 to 599.");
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
