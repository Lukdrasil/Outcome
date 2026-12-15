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
        ForVeryTypes(error, o => o.Statuses).Select(r => (int?)r.Action).FirstOrDefault() ?? StatusOf(error.Public.GetType());

    public int StatusOf(Type errorType)
    {
        // The closest type that states its status. A rule for the types up to it is stronger, a rule for its kind is weaker.
        Type statedOn = errorType;
        ErrorStatusAttribute? stated;
        while ((stated = statedOn.GetCustomAttribute<ErrorStatusAttribute>(inherit: false)) is null && statedOn != typeof(Error))
        {
            statedOn = statedOn.BaseType!;
        }

        List<Rule<int>> rules = [.. StrongestFirst(errorType, o => o.Statuses)];
        return stated is null || statedOn.IsAssignableFrom(rules[0].ErrorType) ? rules[0].Action : stated.StatusCode;
    }

    /// <summary>The response of the strongest handler that has one.</summary>
    public IResult? Handle(AnsweredError error, HttpContext httpContext) =>
        StrongestFirst(error, o => o.Handlers).Select(r => r.Action(r.Error, httpContext)).FirstOrDefault(answer => answer is not null);

    /// <summary>Makes every change of the problem. The strongest one is the last, so it has the last word.</summary>
    public void Customize(AnsweredError error, ProblemDetails problem)
    {
        foreach ((Error changed, Action<Error, ProblemDetails> change) in StrongestFirst(error, o => o.ProblemChanges).Reverse())
        {
            change(changed, problem);
        }
    }

    // A rule for a whole kind must not see what an error hides; only a rule for that very type knows about it.
    private IEnumerable<(Error Error, T Action)> StrongestFirst<T>(AnsweredError error, Func<ErrorMappingOptions, IEnumerable<Rule<T>>> rules) =>
        ForVeryTypes(error, rules).Concat(StrongestFirst(error.Public.GetType(), rules)
            .Where(rule => rule.ErrorType != error.Public.GetType())
            .Select(rule => (error.Public, rule.Action)));

    private IEnumerable<(Error Error, T Action)> ForVeryTypes<T>(AnsweredError error, Func<ErrorMappingOptions, IEnumerable<Rule<T>>> rules) =>
        from asked in error.OriginalFirst
        from rule in StrongestFirst(asked.GetType(), rules)
        where rule.ErrorType == asked.GetType()
        select (asked, rule.Action);

    // The order of the rules: the very type on any level, then the closest level, on it the most derived type, and the last call for it.
    private IEnumerable<Rule<T>> StrongestFirst<T>(Type errorType, Func<ErrorMappingOptions, IEnumerable<Rule<T>>> rules) => _closestFirst
        .SelectMany(level => rules(level).Reverse()
            .Where(rule => rule.ErrorType.IsAssignableFrom(errorType))
            .OrderByDescending(rule => Depth(rule.ErrorType)))
        .OrderByDescending(rule => rule.ErrorType == errorType);

    private static int Depth(Type type) => type.BaseType is { } parent ? Depth(parent) + 1 : 0;
}
