using Lukdrasil.Results;

using Microsoft.AspNetCore.Http.HttpResults;

namespace Shop;

/// <summary>The application's own steps for a chain of results.</summary>
public static class ResultExtensions
{
    extension<T>(Result<T> result)
    {
        /// <summary>Fails when the value does not meet the condition.</summary>
        public Result<T> Ensure(Func<T, bool> condition, Error error) =>
            result.Bind(value => condition(value) ? Result.Success(value) : error);
    }

    extension<T>(Task<Result<T>> task)
    {
        /// <summary>Answers 201 with the address of the new resource.</summary>
        public Task<Result<Created<T>>> CreatedAt(Func<T, string> address) =>
            task.MapAsync(value => TypedResults.Created(address(value), value));
    }
}
