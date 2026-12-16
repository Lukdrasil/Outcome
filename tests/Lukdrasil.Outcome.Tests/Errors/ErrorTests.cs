using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Http;

namespace Lukdrasil.Outcome.Tests;

public class ErrorTests
{
    public sealed record DoorLocked(string Owner) : LockedError("DOOR.LOCKED", "Locked.");

    // No default branch: this does not compile when a case is missing.
    private static string Case(Error error) => error switch
    {
        InvalidError => "invalid",
        UnauthorizedError => "unauthorized",
        ForbiddenError => "forbidden",
        NotFoundError => "not found",
        ConflictError => "conflict",
        RateLimitError => "rate limit",
        UnavailableError => "unavailable",
        FailureError => "failure",
    };

    [Fact]
    public void A_switch_over_the_cases_is_exhaustive_and_covers_derived_errors()
    {
        Assert.Equal("not found", Case(Error.NotFound("C", "d")));
        Assert.Equal("invalid", Case(Error.Unprocessable("C", "d")));
        Assert.Equal("unavailable", Case(Error.Upstream("C", "d")));
        Assert.Equal("conflict", Case(new DoorLocked("Ada")));
    }

    [Fact]
    public void Validation_errors_compare_by_fields()
    {
        Assert.Equal(Error.Validation("a", "m", "c"), Error.Validation("a", "m", "c"));
        Assert.Equal(Error.Validation("a", "m").GetHashCode(), Error.Validation("a", "m").GetHashCode());
        Assert.NotEqual(Error.Validation("a", "m"), Error.Validation("b", "m"));
        Assert.NotEqual<Error>(new InvalidError("C", "d") { Fields = [new("a", "m")] }, new InvalidError("C", "d"));
    }

    [Fact]
    public void Errors_of_different_types_or_details_differ()
    {
        Assert.NotEqual(Error.Conflict("C", "d"), Error.Locked("C", "d"));
        Assert.NotEqual(Error.Conflict("C", "d"), Error.NotFound("C", "d"));
        Assert.NotEqual<Error>(new DoorLocked("Ada"), new DoorLocked("Bob"));
        Assert.Equal(Error.Conflict("C", "d").With("a", 1), Error.Conflict("C", "d").With("a", 1));
        Assert.NotEqual(Error.Conflict("C", "d").With("a", 1), Error.Conflict("C", "d").With("a", 2));
    }

    [Fact]
    public void With_adds_data_and_keeps_the_original_and_the_type()
    {
        Error original = new DoorLocked("Ada");
        Error changed = original.With("until", 5).With("by", "Bob");

        Assert.Empty(original.Details);
        Assert.Equal("Ada", Assert.IsType<DoorLocked>(changed).Owner);
        Assert.Equal(["until", "by"], changed.Details.Keys);
        Assert.Contains("until = 5", changed.ToString(), StringComparison.Ordinal);
    }

    // The response had the member twice.
    [Theory]
    [InlineData("status")]
    [InlineData("errors")]
    public void With_rejects_the_members_of_the_problem_response(string name) =>
        Assert.Throws<ArgumentException>(() => Error.Conflict("C", "d").With(name, 5));

    // It threw for the static type Error, and worked for the types derived from it.
    [Fact]
    public void An_error_serializes_with_the_members_of_its_own_type()
    {
        const string json = """{"Owner":"Ada","Code":"DOOR.LOCKED","Description":"Locked.","Details":{"until":5}}""";
        Error error = new DoorLocked("Ada").With("until", 5);

        Assert.Equal(json, JsonSerializer.Serialize(error));
        Assert.Equal(json, JsonSerializer.Serialize((DoorLocked)error));
        Assert.Equal(json, JsonSerializer.Serialize(error, ErrorJson.Default.Error));
        Assert.Equal($$"""{"Reason":{{json}}}""", JsonSerializer.Serialize(new { Reason = error }));
        Assert.Equal("Ada", JsonSerializer.Deserialize<DoorLocked>(json)!.Owner);
        Assert.Contains("derived", Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize<Error>(json)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_stays_an_error_in_a_result_of_any_response()
    {
        Result<IResult> response = Error.Conflict("C", "d");
        Result<object> anything = Error.Conflict("C", "d");

        Assert.False(response.IsSuccess);
        Assert.False(anything.IsSuccess);
    }

    [Fact]
    public void Validation_error_prints_its_fields() =>
        Assert.Contains("name: Required.", Error.Validation("name", "Required.").ToString(), StringComparison.Ordinal);

    [Fact]
    public void Validation_error_needs_a_field() =>
        Assert.Throws<ArgumentException>(() => Error.Validation([]));

    // A cast must not change an error, nor the empty data every error shares.
    [Fact]
    public void The_data_of_an_error_cannot_be_changed()
    {
        Error plain = Error.Conflict("C", "d");
        Error withData = plain.With("a", 1);
        Error merged = Result.Combine(Error.Validation("x", "Bad.").With("a", 1), Error.Validation("y", "Bad.")).Error;

        foreach (Error error in new[] { plain, withData, merged })
        {
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, object?>)error.Details).Add("b", 2));
        }
    }

    [Fact]
    public void Data_cannot_take_the_name_of_a_member_in_any_case() =>
        Assert.Throws<ArgumentException>(() => Error.Conflict("C", "d").With("Status", 1));

    [Fact]
    public void A_validation_error_without_fields_still_prints_and_compares()
    {
        InvalidError error = new("C", "d") { Fields = null! };

        Assert.Empty(error.Fields);
        Assert.Contains("C", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(new InvalidError("C", "d"), error);
    }

    [Fact]
    public void A_validation_error_keeps_its_fields_when_the_callers_list_changes()
    {
        List<FieldError> fields = [new("a", "m")];
        InvalidError error = new("C", "d") { Fields = fields };

        fields.Add(new("b", "m"));
        fields[0] = new("c", "m");

        Assert.Equal([new FieldError("a", "m")], error.Fields);
        Assert.Equal(new InvalidError("C", "d") { Fields = [new("a", "m")] }, error);
    }

    [Fact]
    public void A_validation_error_keeps_its_fields_when_the_callers_array_changes()
    {
        FieldError[] fields = [new("a", "m")];
        InvalidError error = new("C", "d") { Fields = fields };

        fields[0] = new("c", "m");

        Assert.Equal([new FieldError("a", "m")], error.Fields);
    }

    public sealed record Holder(Result<int> Count);

    [Fact]
    public void A_result_inside_an_object_says_it_is_not_serializable_without_reflection() =>
        Assert.Contains(
            "not serializable",
            Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(new Holder(1), ErrorJson.Default.Holder)).Message,
            StringComparison.Ordinal);
}

// Metadata without reflection, as under native AOT.
[JsonSerializable(typeof(Error))]
[JsonSerializable(typeof(ErrorTests.DoorLocked))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(ErrorTests.Holder))]
internal sealed partial class ErrorJson : JsonSerializerContext;
