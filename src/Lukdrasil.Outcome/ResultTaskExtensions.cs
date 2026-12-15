using Microsoft.AspNetCore.Http.HttpResults;

namespace Lukdrasil.Outcome;

/// <summary>The steps of a result on a result that is still being computed, so a chain needs a single <see langword="await"/>.</summary>
public static class ResultTaskExtensions
{
    extension(Task<Result> task)
    {
        /// <inheritdoc cref="Result.Bind(Func{Result})"/>
        public async Task<Result> BindAsync(Func<Result> next) => (await task.ConfigureAwait(false)).Bind(next);

        /// <inheritdoc cref="Result.BindAsync(Func{Task{Result}})"/>
        public async Task<Result> BindAsync(Func<Task<Result>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);

        /// <inheritdoc cref="Result.Bind(Func{Result})"/>
        public async Task<Result<TOut>> BindAsync<TOut>(Func<Result<TOut>> next) => (await task.ConfigureAwait(false)).Bind(next);

        /// <inheritdoc cref="Result.BindAsync(Func{Task{Result}})"/>
        public async Task<Result<TOut>> BindAsync<TOut>(Func<Task<Result<TOut>>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);

        /// <inheritdoc cref="Result.MapError"/>
        public async Task<Result<Unit, TOut>> MapErrorAsync<TOut>(Func<Error, TOut> map) where TOut : notnull =>
            (await task.ConfigureAwait(false)).MapError(map);
    }

    extension<T>(Task<Result<T>> task)
    {
        /// <inheritdoc cref="Result{T}.Map"/>
        public async Task<Result<TOut>> MapAsync<TOut>(Func<T, TOut> map) => (await task.ConfigureAwait(false)).Map(map);

        /// <inheritdoc cref="Result{T}.MapAsync"/>
        public async Task<Result<TOut>> MapAsync<TOut>(Func<T, Task<TOut>> map) =>
            await (await task.ConfigureAwait(false)).MapAsync(map).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T}.MapError"/>
        public async Task<Result<T, TOut>> MapErrorAsync<TOut>(Func<Error, TOut> map) where TOut : notnull =>
            (await task.ConfigureAwait(false)).MapError(map);

        /// <inheritdoc cref="Result{T}.Bind(Func{T, Result})"/>
        public async Task<Result<TOut>> BindAsync<TOut>(Func<T, Result<TOut>> next) => (await task.ConfigureAwait(false)).Bind(next);

        /// <inheritdoc cref="Result{T}.Bind(Func{T, Result})"/>
        public async Task<Result> BindAsync(Func<T, Result> next) => (await task.ConfigureAwait(false)).Bind(next);

        /// <inheritdoc cref="Result{T}.BindAsync(Func{T, Task{Result}})"/>
        public async Task<Result<TOut>> BindAsync<TOut>(Func<T, Task<Result<TOut>>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T}.BindAsync(Func{T, Task{Result}})"/>
        public async Task<Result> BindAsync(Func<T, Task<Result>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T}.Ensure(Func{T, bool}, Error)"/>
        public async Task<Result<T>> EnsureAsync(Func<T, bool> condition, Error error) =>
            (await task.ConfigureAwait(false)).Ensure(condition, error);

        /// <inheritdoc cref="Result{T}.Ensure(Func{T, bool}, Func{T, Error})"/>
        public async Task<Result<T>> EnsureAsync(Func<T, bool> condition, Func<T, Error> error) =>
            (await task.ConfigureAwait(false)).Ensure(condition, error);

        /// <inheritdoc cref="Result{T}.CreatedAt"/>
        public async Task<Result<Created<T>>> CreatedAtAsync(Func<T, string> address) =>
            (await task.ConfigureAwait(false)).CreatedAt(address);
    }

    extension<T, TError>(Task<Result<T, TError>> task) where TError : notnull
    {
        /// <inheritdoc cref="Result{T, TError}.Map"/>
        public async Task<Result<TOut, TError>> MapAsync<TOut>(Func<T, TOut> map) => (await task.ConfigureAwait(false)).Map(map);

        /// <inheritdoc cref="Result{T, TError}.MapAsync"/>
        public async Task<Result<TOut, TError>> MapAsync<TOut>(Func<T, Task<TOut>> map) =>
            await (await task.ConfigureAwait(false)).MapAsync(map).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T, TError}.MapError"/>
        public async Task<Result<T, TOut>> MapErrorAsync<TOut>(Func<TError, TOut> map) where TOut : notnull =>
            (await task.ConfigureAwait(false)).MapError(map);

        /// <inheritdoc cref="Result{T, TError}.Bind"/>
        public async Task<Result<TOut, TError>> BindAsync<TOut>(Func<T, Result<TOut, TError>> next) =>
            (await task.ConfigureAwait(false)).Bind(next);

        /// <inheritdoc cref="Result{T, TError}.BindAsync"/>
        public async Task<Result<TOut, TError>> BindAsync<TOut>(Func<T, Task<Result<TOut, TError>>> next) =>
            await (await task.ConfigureAwait(false)).BindAsync(next).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T, TError}.Ensure(Func{T, bool}, TError)"/>
        public async Task<Result<T, TError>> EnsureAsync(Func<T, bool> condition, TError error) =>
            (await task.ConfigureAwait(false)).Ensure(condition, error);

        /// <inheritdoc cref="Result{T, TError}.Ensure(Func{T, bool}, Func{T, TError})"/>
        public async Task<Result<T, TError>> EnsureAsync(Func<T, bool> condition, Func<T, TError> error) =>
            (await task.ConfigureAwait(false)).Ensure(condition, error);

        /// <inheritdoc cref="Result{T, TError}.CreatedAt"/>
        public async Task<Result<Created<T>, TError>> CreatedAtAsync(Func<T, string> address) =>
            (await task.ConfigureAwait(false)).CreatedAt(address);
    }
}
