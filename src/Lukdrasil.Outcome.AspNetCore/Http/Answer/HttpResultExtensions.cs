using Microsoft.AspNetCore.Http;

namespace Lukdrasil.Outcome;

/// <summary>
/// Turns a result into an <see cref="IResult"/>, where one is needed: an MVC action, a handler declared to return <see cref="IResult"/>, or
/// another error answered from OnError.
/// </summary>
public static class HttpResultExtensions
{
    extension<T>(Result<T> result)
    {
        /// <summary>The response for this result: the value, 204 without one, or the problem of the error.</summary>
        /// <example><code>return service.Find(id).ToHttpResult();</code></example>
        public ResultHttpResult<T> ToHttpResult() => new(result);
    }

    extension(Result result)
    {
        /// <summary>The response for this result: 204, or the problem of the error.</summary>
        public ResultHttpResult<Unit> ToHttpResult() => new(result);
    }

    extension(Error error)
    {
        /// <summary>The response for this error: its problem.</summary>
        /// <example><code>o.OnError&lt;OtherTenant&gt;(_ =&gt; OrderErrors.NotFound.ToHttpResult())</code></example>
        public ErrorHttpResult ToHttpResult()
        {
            ArgumentNullException.ThrowIfNull(error);
            return new(error);
        }
    }
}
