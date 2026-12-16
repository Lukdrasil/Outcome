using System.Collections.Frozen;
using System.Runtime.InteropServices;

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
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "type", "title", "status", "detail", "instance", "errors", ErrorCodes);

    /// <summary>Whether the response has a member of this name. Data under such a name would appear in the JSON twice.</summary>
    public static bool IsMember(string name) => _members.Contains(name);

    /// <summary>What we say about our own failure may name hosts, paths or tables. It belongs to the log.</summary>
    public static bool IsSecret(int status) => status >= StatusCodes.Status500InternalServerError;

    // OpenAPI announces the body with the fields for such a type. Its errors member is optional, so an error without fields fits it too.
    /// <summary>Whether an error of this type answers with its fields, when it has any.</summary>
    public static bool ListsFields(int status, Type errorType) => !IsSecret(status) && typeof(InvalidError).IsAssignableFrom(errorType);

    public static ProblemDetails Create(
        AnsweredError answered, int status, ErrorMapping mapping, (ErrorMapping.Ordered Original, ErrorMapping.Ordered Public) rules)
    {
        Error error = answered.Public;
        Dictionary<string, string?[]>? codes = null;
        ProblemDetails problem = error is InvalidError { Fields.Count: > 0 } invalid && !IsSecret(status)
            ? WithFields(invalid, out codes)
            : new ProblemDetails();
        problem.Status = status;
        problem.Title = string.IsNullOrWhiteSpace(error.Code) ? ReasonPhrases.GetReasonPhrase(status) : error.Code;
        if (!IsSecret(status))
        {
            problem.Detail = error.Description;
            if (error.Details.Count > 0)
            {
                foreach ((string name, object? value) in error.Details)
                {
                    problem.Extensions[name] = value;
                }
            }

            error.WriteTo(problem);
        }

        mapping.Customize(answered, rules, problem);
        Check(problem, status, answered.Original);

        // After the check, which takes every member in the data for a mistake.
        if (codes is { Count: > 0 })
        {
            (problem.Extensions ??= new Dictionary<string, object?>(StringComparer.Ordinal))[ErrorCodes] = codes;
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

        // The extensions are a Dictionary unless a change replaced or cleared them. Its own enumerator allocates nothing.
        if (problem.Extensions is Dictionary<string, object?> extensions)
        {
            foreach ((string name, _) in extensions)
            {
                CheckName(name, error);
            }
        }
        else if (problem.Extensions is not null)
        {
            foreach (string name in problem.Extensions.Keys)
            {
                CheckName(name, error);
            }
        }
    }

    private static void CheckName(string name, Error error)
    {
        if (IsMember(name))
        {
            throw new InvalidOperationException($"The problem of {error.Code} has data named '{name}', which is a member of the response. Use another name.");
        }
    }

    // One code per message, in the same order, so a client can tell which message a code belongs to. A field without codes is left out,
    // and without any code there is nothing to build.
    private static HttpValidationProblemDetails WithFields(InvalidError error, out Dictionary<string, string?[]>? codes)
    {
        HttpValidationProblemDetails problem = new();
        Dictionary<string, string[]> errors = (Dictionary<string, string[]>)problem.Errors;
        ReadOnlySpan<FieldError> fields = error.FieldSpan;
        codes = null;
        foreach (FieldError field in fields)
        {
            Append(errors, field.Field, field.Message);
            if (field.Code is not null)
            {
                codes ??= new(StringComparer.Ordinal);
            }
        }

        if (codes is null)
        {
            return problem;
        }

        foreach (FieldError field in fields)
        {
            Append(codes, field.Field, field.Code);
        }

        foreach ((string field, string?[] fieldCodes) in codes)
        {
            if (Array.TrueForAll(fieldCodes, code => code is null))
            {
                codes.Remove(field);
            }
        }

        return problem;
    }

    private static void Append<T>(Dictionary<string, T[]> byField, string field, T item)
    {
        ref T[]? items = ref CollectionsMarshal.GetValueRefOrAddDefault(byField, field, out _);
        items = items is null ? [item] : [.. items, item];
    }
}
