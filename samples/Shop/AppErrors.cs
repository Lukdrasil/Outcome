using Lukdrasil.Results;

namespace Shop;

/// <summary>A category the library does not have. Program.cs gives it the status 423.</summary>
public sealed record LockedError(string Code, string Description) : Error(Code, Description, ErrorKind.Conflict);

/// <summary>Adds the new category next to Error.NotFound, Error.Conflict and the others.</summary>
public static class AppErrors
{
    extension(Error)
    {
        public static Error Locked(string code, string description) => new LockedError(code, description);
    }
}
