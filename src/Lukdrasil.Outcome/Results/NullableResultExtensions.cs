using System.ComponentModel;

namespace Lukdrasil.Outcome;

/// <summary>Turns a value that may be missing into a result.</summary>
public static class NullableResultExtensions
{
    extension<T>(T? value) where T : class
    {
        /// <summary>A success with the value, or a failure with the error when there is no value.</summary>
        /// <example><code>users.Find(id).ToResult(UserErrors.NotFound)</code></example>
        public Result<T> ToResult(Error error) => value is null ? Result<T>.Failure(error) : Result<T>.Success(value);
    }

    extension<T>(T? value) where T : struct
    {
        /// <inheritdoc cref="ToResult{T}(T, Error)"/>
        public Result<T> ToResult(Error error) => value is { } found ? Result<T>.Success(found) : Result<T>.Failure(error);
    }

    extension<T>(Task<T?> task) where T : class
    {
        /// <summary>A success with the value, or a failure with the error when there is no value.</summary>
        /// <example><code>users.FindAsync(id).ToResultAsync(UserErrors.NotFound)</code></example>
        public async Task<Result<T>> ToResultAsync(Error error) => (await task.ConfigureAwait(false)).ToResult(error);
    }

    extension<T>(Task<T?> task) where T : struct
    {
        /// <inheritdoc cref="ToResultAsync{T}(Task{T}, Error)"/>
        public async Task<Result<T>> ToResultAsync(Error error) => (await task.ConfigureAwait(false)).ToResult(error);
    }

    extension<T>(Task<T> task)
    {
        /// <summary>A task is never missing: this would always be a success. Use <c>ToResultAsync</c>.</summary>
        [Obsolete("The task itself would become the value. Use ToResultAsync.", error: true)]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Result<Task<T>> ToResult(Error error) => throw new NotSupportedException();
    }
}
