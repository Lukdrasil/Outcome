using BenchmarkDotNet.Attributes;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Lukdrasil.Outcome.Benchmarks;

// A result written as the response of an endpoint, without the server around it.
[MemoryDiagnoser]
public class HttpBenchmarks
{
    private readonly IResult _value = Result.Success(new User(1, "Ada")).ToHttpResult();
    private readonly IResult _notFound = ((Result<User>)Error.NotFound("USER.NOT_FOUND", "No such user.")).ToHttpResult();
    private readonly IResult _userNotFound = ((Result<User>)new UserNotFound(1)).ToHttpResult();
    private readonly IResult _validation = ((Result<User>)Error.Validation(
        [new("name", "Required.", "NAME.REQUIRED"), new("name", "Too short."), new("age", "Must be positive.")])).ToHttpResult();
    private readonly IResult _validationWithoutCodes = ((Result<User>)Error.Validation(
        [new("name", "Required."), new("name", "Too short."), new("age", "Must be positive.")])).ToHttpResult();
    private readonly IResult _hidden = ((Result<User>)new OtherTenant("acme")).ToHttpResult();
    private readonly IResult _failure = ((Result<User>)Error.Failure("DB.DOWN", "db01.internal refused")).ToHttpResult();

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
