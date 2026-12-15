namespace Lukdrasil.Results;

/// <summary>What went wrong, independent of any transport. The HTTP package maps each kind to a status code.</summary>
public enum ErrorKind
{
    /// <summary>An unexpected failure on our side. The default. HTTP 500.</summary>
    Failure = 0,

    /// <summary>The input is malformed or fails validation. HTTP 400.</summary>
    Invalid,

    /// <summary>The caller is not authenticated. HTTP 401.</summary>
    Unauthorized,

    /// <summary>The caller may not do this. HTTP 403.</summary>
    Forbidden,

    /// <summary>The target does not exist. HTTP 404.</summary>
    NotFound,

    /// <summary>The operation conflicts with the current state. HTTP 409.</summary>
    Conflict,

    /// <summary>The input is well-formed but cannot be processed. HTTP 422.</summary>
    Unprocessable,

    /// <summary>The caller sent too many requests. HTTP 429.</summary>
    TooManyRequests,

    /// <summary>A system we depend on answered wrongly or not at all. HTTP 502.</summary>
    Upstream,

    /// <summary>We cannot serve the request right now. HTTP 503.</summary>
    Unavailable,
}
