using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Lukdrasil.Outcome;

/// <summary>Answers a success with 201.</summary>
// Not a member of Result<T>: there Result<Created<T>> would need Result<Created<Created<T>>>, and so on, which native AOT cannot compile.
public static class CreatedAtExtensions
{
    extension<T>(Result<T> result)
    {
        /// <summary>Answers a success with 201, the address of the new resource and the value as the body.</summary>
        /// <example><code>service.Create(request).CreatedAt(order => $"/orders/{order.Id}")</code></example>
        public Result<Created<T>> CreatedAt(Func<T, string> address) => result.Map(value => TypedResults.Created(address(value), value));
    }

    extension<T>(Task<Result<T>> task)
    {
        /// <inheritdoc cref="CreatedAt{T}(Result{T}, Func{T, string})"/>
        public async Task<Result<Created<T>>> CreatedAtAsync(Func<T, string> address) =>
            (await task.ConfigureAwait(false)).CreatedAt(address);
    }
}
