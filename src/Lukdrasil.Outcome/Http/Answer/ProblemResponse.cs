using System.Collections.Frozen;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace Lukdrasil.Outcome;

// The body of an error response.
internal static class ProblemResponse
{
    /// <summary>The member of a validation problem with the codes of the fields.</summary>
    private const string ErrorCodes = "errorCodes";

    private static readonly FrozenSet<string> _members =
        FrozenSet.Create(StringComparer.Ordinal, "type", "title", "status", "detail", "instance", "errors", ErrorCodes);

    /// <summary>Whether the response has a member of this name. Data under such a name would appear in the JSON twice.</summary>
    public static bool IsMember(string name) => _members.Contains(name);

    /// <summary>What we say about our own failure may name hosts, paths or tables. It belongs to the log.</summary>
    public static bool IsSecret(int status) => status >= StatusCodes.Status500InternalServerError;

    public static ProblemDetails Create(AnsweredError answered, int status, ErrorMapping mapping)
    {
        Error error = answered.Public;
        Dictionary<string, string[]>? codes = null;
        ProblemDetails problem = !IsSecret(status) && error is InvalidError { Fields.Count: > 0 } invalid ? WithFields(invalid, out codes) : new ProblemDetails();
        problem.Status = status;
        problem.Title = string.IsNullOrWhiteSpace(error.Code) ? ReasonPhrases.GetReasonPhrase(status) : error.Code;
        if (!IsSecret(status))
        {
            problem.Detail = error.Description;
            foreach ((string name, object? value) in error.Details)
            {
                problem.Extensions[name] = value;
            }

            error.WriteTo(problem);
        }

        mapping.Customize(answered, problem);
        Check(problem, status, answered.Original);

        // After the check, which takes every member in the data for a mistake.
        if (codes is { Count: > 0 })
        {
            problem.Extensions[ErrorCodes] = codes;
        }

        return problem;
    }

    // Found by the first test or request that gets this error. Let through, OpenAPI and the log would say something else than the response.
    private static void Check(ProblemDetails problem, int status, Error error)
    {
        if (problem.Status != status)
        {
            throw new InvalidOperationException($"A change of the problem set the status of {error.Code} to {problem.Status}. "
                + "Set it with MapStatus or [ErrorStatus], or answer with another error from OnError.");
        }

        foreach (string name in problem.Extensions.Keys)
        {
            if (IsMember(name))
            {
                throw new InvalidOperationException($"The problem of {error.Code} has data named '{name}', which is a member of the response. Use another name.");
            }
        }
    }

    private static HttpValidationProblemDetails WithFields(InvalidError error, out Dictionary<string, string[]> codes)
    {
        HttpValidationProblemDetails problem = new();
        codes = new(StringComparer.Ordinal);
        foreach (FieldError field in error.Fields)
        {
            problem.Errors[field.Field] = Append(problem.Errors, field.Field, field.Message);
            if (field.Code is not null)
            {
                codes[field.Field] = Append(codes, field.Field, field.Code);
            }
        }

        return problem;
    }

    private static string[] Append(IDictionary<string, string[]> byField, string field, string item) =>
        byField.TryGetValue(field, out string[]? items) ? [.. items, item] : [item];
}
