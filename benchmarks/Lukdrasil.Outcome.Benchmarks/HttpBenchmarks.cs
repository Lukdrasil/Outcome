using BenchmarkDotNet.Attributes;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Lukdrasil.Outcome.Benchmarks;

// A result written as the response of an endpoint, without the server around it.
[MemoryDiagnoser]
public class HttpBenchmarks
{
    private readonly IResult _value = Answer(Result.Success(new User(1, "Ada")));
    private readonly IResult _notFound = Answer(Error.NotFound("USER.NOT_FOUND", "No such user."));
    private readonly IResult _userNotFound = Answer(new UserNotFound(1));
    private readonly IResult _validation = Answer(Error.Validation(
        [new("name", "Required.", "NAME.REQUIRED"), new("name", "Too short."), new("age", "Must be positive.")]));
    private readonly IResult _validationWithoutCodes = Answer(Error.Validation(
        [new("name", "Required."), new("name", "Too short."), new("age", "Must be positive.")]));
    private readonly IResult _hidden = Answer(new OtherTenant("acme"));
    private readonly IResult _failure = Answer(Error.Failure("DB.DOWN", "db01.internal refused"));

    private HttpContext _plain = null!;
    private HttpContext _inGroups = null!;
    private HttpContext _handled = null!;
    private HttpContext _outsideEndpoint = null!;

    [GlobalSetup]
    public void Setup()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.Configure<ErrorMappingOptions>(o => o.MapStatus<ConflictError>(409).CustomizeProblem<Error>((_, p) => p.Extensions["docs"] = "/docs"));
        IServiceProvider provider = services.BuildServiceProvider();

        _plain = Context(provider);
        _inGroups = Context(provider,
            new ErrorMappingOptions().MapStatus<InvalidError>(422).OnError<RateLimitError>(_ => null),
            new ErrorMappingOptions().MapStatus<NotFoundError>(404).CustomizeProblem<NotFoundError>((_, p) => p.Extensions["help"] = "/help"));
        _handled = Context(provider, new ErrorMappingOptions().OnError<NotFoundError>(_ => TypedResults.NotFound()));
        _outsideEndpoint = Context(provider);
        _outsideEndpoint.SetEndpoint(null);
    }

    [Benchmark(Baseline = true)]
    public Task Value() => _value.ExecuteAsync(_plain);

    [Benchmark]
    public Task NotFound() => _notFound.ExecuteAsync(_plain);

    [Benchmark]
    public Task DerivedNotFound() => _userNotFound.ExecuteAsync(_plain);

    [Benchmark]
    public Task NotFoundInGroups() => _notFound.ExecuteAsync(_inGroups);

    [Benchmark]
    public Task NotFoundHandled() => _notFound.ExecuteAsync(_handled);

    [Benchmark]
    public Task NotFoundOutsideEndpoint() => _notFound.ExecuteAsync(_outsideEndpoint);

    [Benchmark]
    public Task Validation() => _validation.ExecuteAsync(_plain);

    [Benchmark]
    public Task ValidationWithoutCodes() => _validationWithoutCodes.ExecuteAsync(_plain);

    [Benchmark]
    public Task PublicError() => _hidden.ExecuteAsync(_plain);

    [Benchmark]
    public Task ServerError() => _failure.ExecuteAsync(_plain);

    // 0.0.1, the baseline, has a result that is an IResult itself.
#if BASELINE
    private static IResult Answer(Result<User> result) => result;
#else
    private static IResult Answer(Result<User> result) => result.ToHttpResult();
#endif

    private static DefaultHttpContext Context(IServiceProvider services, params ErrorMappingOptions[] groups)
    {
        DefaultHttpContext context = new() { RequestServices = services };
        context.Response.Body = Stream.Null;
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(groups), "x"));
        return context;
    }

    public sealed record User(int Id, string Name);

    public sealed record UserNotFound(int Id) : NotFoundError("USER.NOT_FOUND", $"No user {Id}.");

    public sealed record OtherTenant(string Tenant) : ForbiddenError("ORDER.OTHER_TENANT", $"Belongs to {Tenant}.")
    {
        protected override Error PublicError => Error.NotFound("ORDER.NOT_FOUND", "No such order.");
    }
}
