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
        ProblemDetails problem = !IsSecret(status) && error is InvalidError { Fields.Count: > 0 } invalid ? WithFields(invalid) : new ProblemDetails();
        string[] ownNames = [.. problem.Extensions.Keys];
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
        Check(problem, status, ownNames, answered.Original);
        return problem;
    }

    // Found by the first test or request that gets this error. Let through, OpenAPI and the log would say something else than the response.
    private static void Check(ProblemDetails problem, int status, string[] ownNames, Error error)
    {
        if (problem.Status != status)
        {
            throw new InvalidOperationException($"A change of the problem set the status of {error.Code} to {problem.Status}. "
                + "Set it with MapStatus or [ErrorStatus], or answer with another error from OnError.");
        }

        if (problem.Extensions.Keys.Except(ownNames).FirstOrDefault(IsMember) is { } name)
        {
            throw new InvalidOperationException($"The problem of {error.Code} has data named '{name}', which is a member of the response. Use another name.");
        }
    }

    private static HttpValidationProblemDetails WithFields(InvalidError error)
    {
        HttpValidationProblemDetails problem = new(error.Fields
            .GroupBy(f => f.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.Message).ToArray(), StringComparer.Ordinal));

        Dictionary<string, string[]> codes = error.Fields
            .Where(f => f.Code is not null)
            .GroupBy(f => f.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.Code!).ToArray(), StringComparer.Ordinal);
        if (codes.Count > 0)
        {
            problem.Extensions[ErrorCodes] = codes;
        }

        return problem;
    }
}
