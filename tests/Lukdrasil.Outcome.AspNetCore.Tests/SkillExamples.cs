using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

// The code of the agent skill in skills/lukdrasil-outcome. Each region is one C# block there, so the skill shows only code that compiles.
// SkillExamplesTests keeps the two equal. The code around the regions only makes them compile.
namespace Lukdrasil.Outcome.AspNetCore.Tests.Skill;

public sealed record User(Guid Id, string Name, string Email, bool IsAdmin = false);

public sealed record RegisterUser(string Name, string Email);

public sealed record NewUser(string Name, string Email);

public interface IUserStore
{
    Task<User?> FindAsync(Guid id, CancellationToken ct);

    Task<User> AddAsync(NewUser user, CancellationToken ct);

    Task DeleteAsync(Guid id, CancellationToken ct);
}

#region user-errors
public static class UserErrors
{
    public static readonly Error NotFound = Error.NotFound("USER.NOT_FOUND", "No such user.");
    public static Error EmailTaken(string email) => Error.Conflict("USER.EMAIL_TAKEN", $"{email} is already registered.");
}
#endregion

public sealed class UserService(IUserStore users)
{
    #region return-a-result
    public async Task<Result<User>> GetAsync(Guid id, CancellationToken ct) =>
        await users.FindAsync(id, ct) is { } user ? user : UserErrors.NotFound;
    #endregion

    #region return-value-or-error
    public Result<User> Rename(User user, string name) =>
        string.IsNullOrWhiteSpace(name) ? Error.Validation("name", "Required.") : user with { Name = name };

    public Result Remove(User user) =>
        user.IsAdmin ? Error.Forbidden("USER.ADMIN", "An administrator cannot be removed.") : Result.Success();
    #endregion

    public Task<Result<User>> RegisterAsync(RegisterUser request, CancellationToken ct) =>
        Validation.Validate(request).MapAsync(user => users.AddAsync(user, ct));

    public Task<Result> DeleteAsync(Guid id, CancellationToken ct) => GetAsync(id, ct)
        .EnsureAsync(user => !user.IsAdmin, user => new UserIsAdmin(user.Id))
        .BindAsync(async user =>
        {
            await users.DeleteAsync(user.Id, ct);
            return Result.Success();
        });
}

public sealed record UserIsAdmin(Guid Id) : ForbiddenError("USER.ADMIN", "An administrator cannot be deleted.");

public static class Reading
{
    #region read-a-result
    public static Result<string> Greet(Result<User> found, Result allowed)
    {
        if (!found.TryGetValue(out User? user, out Error? error))
        {
            return error;
        }

        if (allowed.IsFailure(out error))
        {
            return error;
        }

        return $"Hello, {user.Name}.";
    }

    public static string Describe(Result<User> result) => result switch
    {
        User user => user.Name,
        NotFoundError => "nobody",
        Error error => error.Description,
    };
    #endregion
}

public sealed record Customer(int Id, int Quota);

public sealed record Order(int Id, int CustomerId, int Quantity, bool IsShipped = false);

public sealed record PlaceOrder(int CustomerId, int Quantity);

public static class OrderErrors
{
    public static readonly Error NotFound = Error.NotFound("ORDER.NOT_FOUND", "No such order.");
    public static readonly Error Shipped = Error.Locked("ORDER.SHIPPED", "The order is already on its way.");
}

public sealed class OrderService
{
    #region chain-steps
    public Task<Result<Order>> PlaceAsync(PlaceOrder request) =>
        from customer in FindCustomerAsync(request.CustomerId)   // Task<Result<Customer>>
        from _ in CheckQuota(customer, request.Quantity)         // Result
        from order in SaveAsync(customer, request)               // Task<Result<Order>>
        select order;

    public Task<Result> CancelAsync(int id) => FindAsync(id)
        .EnsureAsync(order => !order.IsShipped, OrderErrors.Shipped)
        .BindAsync(order => DeleteAsync(order.Id));
    #endregion

    private static Task<Result<Customer>> FindCustomerAsync(int id) => Task.FromResult<Result<Customer>>(new Customer(id, 10));

    private static Result CheckQuota(Customer customer, int quantity) =>
        quantity > customer.Quota ? new QuotaExceeded(customer.Quota) : Result.Success();

    private static Task<Result<Order>> SaveAsync(Customer customer, PlaceOrder request) =>
        Task.FromResult<Result<Order>>(new Order(1, customer.Id, request.Quantity));

    private static Task<Result<Order>> FindAsync(int id) => Task.FromResult<Result<Order>>(id == 1 ? new Order(1, 1, 1) : OrderErrors.NotFound);

    private static Task<Result> DeleteAsync(int id) => Task.FromResult(Result.Success());
}

#region own-errors
// A kind of rate limit, so 429. The limit goes to the client next to the code.
public sealed record QuotaExceeded(int Limit)
    : RateLimitError("ORDER.QUOTA_EXCEEDED", $"At most {Limit} pieces per order.")
{
    protected override void WriteDetails(IDictionary<string, object?> details) => details["limit"] = Limit;
}

// Not found for good: 410 instead of the 404 of its kind.
[ErrorStatus(410)]
public sealed record Discontinued(string Replacement) : NotFoundError("PRODUCT.DISCONTINUED", "No longer sold.");

// The client gets OrderErrors.NotFound; the log gets this error with the id.
public sealed record OtherCustomersOrder(int Id) : ForbiddenError("ORDER.OTHER_CUSTOMER", $"Order {Id} belongs to somebody else.")
{
    protected override Error PublicError => OrderErrors.NotFound;
}
#endregion

public static class DataForTheClient
{
    public static Error Limit()
    {
        #region with-data
        return Error.RateLimited("ORDER.QUOTA", "Too many pieces.").With("limit", 10);
        #endregion
    }
}

public static class Validation
{
    #region validate-fields
    public static Result<string> CheckName(string name) =>
        string.IsNullOrWhiteSpace(name) ? Error.Validation("name", "Required.", "NAME.REQUIRED") : name;

    public static Result<string> CheckEmail(string email) =>
        email.Contains('@') ? email : Error.Validation("email", "Not an e-mail address.", "EMAIL.INVALID");

    // Both checks run; the client gets the field errors of both at once.
    public static Result<NewUser> Validate(RegisterUser request) =>
        Result.Combine(CheckName(request.Name), CheckEmail(request.Email), (name, email) => new NewUser(name, email));
    #endregion

    public sealed record Failure(string PropertyName, string ErrorMessage, string? ErrorCode);

    public sealed record Outcome(bool IsValid, IReadOnlyList<Failure> Errors);

    public static Result FromValidator(Outcome outcome)
    {
        #region validator-failures
        if (!outcome.IsValid)
        {
            return Error.Validation(outcome.Errors.Select(e => new FieldError(e.PropertyName, e.ErrorMessage, e.ErrorCode)));
        }
        #endregion

        return Result.Success();
    }
}

public static class Host
{
    public static void Run(string[] args)
    {
        #region host
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton<UserService>();

        WebApplication app = builder.Build();
        RouteGroupBuilder api = app.MapGroup("").WithOutcome();
        api.MapUsers();
        app.Run();
        #endregion
    }

    public static void ErrorMapping(WebApplicationBuilder builder, RouteGroupBuilder api)
    {
        #region error-mapping
        // the whole application
        builder.Services.Configure<ErrorMappingOptions>(o => o.MapStatus<InvalidError>(422));

        // a group, or a single endpoint
        api.MapGroup("/orders").WithErrorMapping(o => o
            .CustomizeProblem<ConflictError>((error, problem) => problem.Extensions["help"] = "https://example.com/conflicts")
            .OnError<QuotaExceeded>(error => error.Limit == 0 ? Error.Forbidden("ORDER.CLOSED", "No orders today.").ToHttpResult() : null));
        #endregion
    }

    public static void NativeAot(WebApplicationBuilder builder)
    {
        #region aot-options
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJson.Default));
        #endregion
    }

    public static void ReturnsIResult(RouteGroupBuilder api)
    {
        #region to-http-result
        api.MapGet("/users/{id:guid}/card", async Task<IResult> (Guid id, UserService service, CancellationToken ct) =>
            (await service.GetAsync(id, ct)).ToHttpResult());
        #endregion
    }
}

#region module-endpoints
public static class UserEndpoints
{
    // api is the group of the host, so every endpoint here answers with its result.
    public static void MapUsers(this IEndpointRouteBuilder api)
    {
        RouteGroupBuilder users = api.MapGroup("/users");

        users.MapGet("/{id:guid}", (Guid id, UserService service, CancellationToken ct) => service.GetAsync(id, ct));

        users.MapPost("/", (RegisterUser request, UserService service, CancellationToken ct) =>
            service.RegisterAsync(request, ct).CreatedAtAsync(user => $"/users/{user.Id}"));

        // The default problem response is documented anyway; announce an error where a client needs its exact status.
        users.MapDelete("/{id:guid}", (Guid id, UserService service, CancellationToken ct) => service.DeleteAsync(id, ct))
            .ProducesError<UserIsAdmin>();
    }
}
#endregion

#region aot-context
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Result<User>))]
[JsonSerializable(typeof(Result<Created<User>>))]
[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(RegisterUser))]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
internal sealed partial class AppJson : JsonSerializerContext;
#endregion
