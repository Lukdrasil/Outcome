using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Mvc;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

public sealed record User(int Id, string Name);

public sealed record QuotaExceeded(int Limit) : RateLimitError("QUOTA.EXCEEDED", $"At most {Limit}.");

[ErrorStatus(410)]
public record Discontinued(string Replacement) : NotFoundError("PRODUCT.DISCONTINUED", "No longer sold.")
{
    protected override void WriteDetails(IDictionary<string, object?> details) => details["replacement"] = Replacement;
}

public sealed record Recalled() : Discontinued("none");

[ErrorStatus(502)]
public sealed record BankDown(string Host) : UnavailableError("BANK.DOWN", "d")
{
    protected override void WriteDetails(IDictionary<string, object?> details) => details["host"] = Host;
}

[ErrorStatus(99)]
public sealed record WrongStatus() : ConflictError("W", "w");

public sealed record OtherTenant(string Tenant) : ForbiddenError("ORDER.OTHER_TENANT", $"Belongs to {Tenant}.")
{
    protected override Error PublicError => Error.NotFound("ORDER.NOT_FOUND", "No such order.");
}

// Its public error is of the same type, so it has a public error as well.
public sealed record Reworded(string Secret) : ConflictError("C", Secret)
{
    protected override Error PublicError => this with { Description = "Public.", Secret = "" };
}

public sealed record StepFailed(Error Cause) : FailureError(Cause.Code, Cause.Description)
{
    protected override Error PublicError => Cause;
}

public sealed record Endless(int Number) : ConflictError("C", "endless secret")
{
    protected override Error PublicError => new Endless(Number + 1);
}

public sealed record WritesStatus() : ConflictError("C", "d")
{
    protected override void WriteDetails(IDictionary<string, object?> details) => details["status"] = 418;
}

public sealed record Expired(string Until) : ConflictError("COUPON.EXPIRED", "No longer valid.")
{
    protected override void WriteDetails(IDictionary<string, object?> details) => details["until"] = Until;
}

public sealed record WritesTitle() : ConflictError("C", "d")
{
    protected override void WriteDetails(IDictionary<string, object?> details) => details["Title"] = "mine";
}

public sealed record HiddenInput() : InvalidError("INPUT.HIDDEN", "d")
{
    protected override Error PublicError => Error.NotFound("ORDER.NOT_FOUND", "No such order.");
}

[JsonPolymorphic, JsonDerivedType(typeof(Circle), "circle")]
public abstract record Shape;

public sealed record Circle(int Radius) : Shape;

public sealed class UsersController : ControllerBase
{
    [HttpGet("/mvc/{id:int}")]
    public ResultHttpResult<User> Find(int id) =>
        (id > 0 ? new User(id, "Ada") : (Result<User>)Error.NotFound("USER.NOT_FOUND", "No such user.")).ToHttpResult();

    [HttpGet("/mvc/error")]
    public ErrorHttpResult Fail() => Error.Conflict("C", "d").ToHttpResult();
}
