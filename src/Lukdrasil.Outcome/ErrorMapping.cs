using System.Reflection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lukdrasil.Outcome;

// The mapping in force at one endpoint: its own, that of its groups and that of the application. Which of them wins is decided here.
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
    }

    public static ErrorMapping Of(HttpContext httpContext) =>
        new(httpContext.RequestServices, httpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<ErrorMappingOptions>() ?? []);

    public static ErrorMapping Of(EndpointBuilder endpoint) =>
        new(endpoint.ApplicationServices, endpoint.Metadata.OfType<ErrorMappingOptions>());

    public int StatusOf(Type errorType)
    {
        // The closest type that states its status. A mapping of the types up to it is stronger, a mapping of its kind is weaker.
        Type statedOn = errorType;
        ErrorStatusAttribute? stated;
        while ((stated = statedOn.GetCustomAttribute<ErrorStatusAttribute>(inherit: false)) is null && statedOn != typeof(Error))
        {
            statedOn = statedOn.BaseType!;
        }

        return StatusOfVery(errorType)
            ?? MappedStatus(errorType, statedOn)
            ?? stated?.StatusCode
            ?? ErrorMappingOptions.Default.StatusOf(errorType, typeof(Error))!.Value;
    }

    /// <summary>The status mapped for this very type, not for its kind.</summary>
    public int? StatusOfVery(Type errorType) => MappedStatus(errorType, errorType);

    /// <summary>The response of the closest handler for this very type, or else for its kind.</summary>
    public IResult? Handle(Error error, bool exactType, HttpContext httpContext) =>
        _closestFirst.Select(level => level.Handle(error, exactType, httpContext)).FirstOrDefault(answer => answer is not null);

    /// <summary>Changes the problem from the application to the endpoint, so that the closest level has the last word.</summary>
    public void Customize(Error error, bool exactTypeOnly, ProblemDetails problem)
    {
        for (int i = _closestFirst.Count - 1; i >= 0; i--)
        {
            _closestFirst[i].Customize(error, exactTypeOnly, problem);
        }
    }

    private int? MappedStatus(Type errorType, Type last) =>
        _closestFirst.Select(level => level.StatusOf(errorType, last)).FirstOrDefault(status => status is not null);
}
