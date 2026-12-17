using System.Collections.Frozen;

namespace Lukdrasil.Outcome;

// The members of an error response. Data under such a name would appear in the JSON twice.
internal static class ProblemMembers
{
    /// <summary>The member of a validation problem with the codes of the fields.</summary>
    public const string ErrorCodes = "errorCodes";

    private static readonly FrozenSet<string> _names =
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "type", "title", "status", "detail", "instance", "errors", ErrorCodes);

    /// <summary>Whether the response has a member of this name, in any case.</summary>
    public static bool Contains(string name) => _names.Contains(name);
}
