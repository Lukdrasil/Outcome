namespace Lukdrasil.Results;

/// <summary>Continues a result that is still being computed, and continues a result with asynchronous work.</summary>
public static class ResultAsyncExtensions
{
    extension<T>(Result<T> result)
    {
        /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
        public async Task<Result<TOut>> BindAsync<TOut>(Func<T, Task<Result<TOut>>> next) =>
            result.TryGetValue(out T? value, out Error? error) ? await next(value).ConfigureAwait(false) : error;

        /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
        public async Task<Result> BindAsync(Func<T, Task<Result>> next) =>
            result.TryGetValue(out T? value, out Error? error) ? await next(value).ConfigureAwait(false) : error;
    }

    extension<T>(Task<Result<T>> task)
    {
        /// <summary>Changes the value of a success; a failure is passed on.</summary>
        public async Task<Result<TOut>> MapAsync<TOut>(Func<T, TOut> map) =>
            (await task.ConfigureAwait(false)).Map(map);

        /// <summary>Changes the error of a failure; a success is passed on.</summary>
        public async Task<Result<T, TOut>> MapErrorAsync<TOut>(Func<Error, TOut> map) where TOut : notnull =>
            (await task.ConfigureAwait(false)).MapError(map);

        /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
        public async Task<Result<TOut>> BindAsync<TOut>(Func<T, Task<Result<TOut>>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);

        /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
        public async Task<Result> BindAsync(Func<T, Task<Result>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);
    }

    extension<T, TError>(Result<T, TError> result) where TError : notnull
    {
        /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
        public async Task<Result<TOut, TError>> BindAsync<TOut>(Func<T, Task<Result<TOut, TError>>> next) =>
            result.TryGetValue(out T? value, out TError? error)
                ? await next(value).ConfigureAwait(false)
                : Result<TOut, TError>.Failure(error);
    }

    extension<T, TError>(Task<Result<T, TError>> task) where TError : notnull
    {
        /// <summary>Changes the value of a success; a failure is passed on.</summary>
        public async Task<Result<TOut, TError>> MapAsync<TOut>(Func<T, TOut> map) =>
            (await task.ConfigureAwait(false)).Map(map);

        /// <summary>Changes the error of a failure; a success is passed on.</summary>
        public async Task<Result<T, TOut>> MapErrorAsync<TOut>(Func<TError, TOut> map) where TOut : notnull =>
            (await task.ConfigureAwait(false)).MapError(map);

        /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
        public async Task<Result<TOut, TError>> BindAsync<TOut>(Func<T, Task<Result<TOut, TError>>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);
    }
}
