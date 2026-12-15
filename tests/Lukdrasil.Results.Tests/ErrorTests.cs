namespace Lukdrasil.Results.Tests;

public class ErrorTests
{
    [Fact]
    public void Factories_set_the_kind()
    {
        Assert.Equal(ErrorKind.Failure, new Error("C", "d").Kind);
        Assert.Equal(
            [ErrorKind.Failure, ErrorKind.Invalid, ErrorKind.Unauthorized, ErrorKind.Forbidden, ErrorKind.NotFound,
                ErrorKind.Conflict, ErrorKind.Unprocessable, ErrorKind.TooManyRequests, ErrorKind.Upstream, ErrorKind.Unavailable],
            new[]
            {
                Error.Failure("C", "d"), Error.Invalid("C", "d"), Error.Unauthorized("C", "d"), Error.Forbidden("C", "d"),
                Error.NotFound("C", "d"), Error.Conflict("C", "d"), Error.Unprocessable("C", "d"), Error.TooManyRequests("C", "d"),
                Error.Upstream("C", "d"), Error.Unavailable("C", "d"),
            }.Select(e => e.Kind));
    }

    // ValidationError used to compare its set by reference, so two equal errors never were.
    [Fact]
    public void Validation_errors_compare_by_fields()
    {
        Assert.Equal(Error.Validation("a", "m", "c"), Error.Validation("a", "m", "c"));
        Assert.Equal(Error.Validation("a", "m").GetHashCode(), Error.Validation("a", "m").GetHashCode());
        Assert.NotEqual(Error.Validation("a", "m"), Error.Validation("b", "m"));
        Assert.NotEqual<Error>(Error.Validation("a", "m"), Error.Invalid(ValidationError.DefaultCode, "One or more validation errors occurred."));
    }

    [Fact]
    public void Validation_error_needs_a_field() =>
        Assert.Throws<ArgumentException>(() => Error.Validation([]));
}
