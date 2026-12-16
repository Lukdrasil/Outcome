using System.ComponentModel;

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
        public async Task<Result> MapErrorAsync(Func<Error, Error> map) => (await task.ConfigureAwait(false)).MapError(map);

        /// <inheritdoc cref="Result.Match"/>
        public async Task<TOut> MatchAsync<TOut>(Func<TOut> onSuccess, Func<Error, TOut> onFailure) =>
            (await task.ConfigureAwait(false)).Match(onSuccess, onFailure);

        /// <inheritdoc cref="Result.Tap"/>
        public async Task<Result> TapAsync(Action action) => (await task.ConfigureAwait(false)).Tap(action);

        /// <inheritdoc cref="Result.TapError"/>
        public async Task<Result> TapErrorAsync(Action<Error> action) => (await task.ConfigureAwait(false)).TapError(action);

        /// <summary>The <c>select</c> of a query expression.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> Select<TOut>(Func<Unit, TOut> select) => (await task.ConfigureAwait(false)).Select(select);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TNext, TOut>(Func<Unit, Result<TNext>> next, Func<Unit, TNext, TOut> select) =>
            (await task.ConfigureAwait(false)).SelectMany(next, select);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TOut>(Func<Unit, Result> next, Func<Unit, Unit, TOut> select) =>
            (await task.ConfigureAwait(false)).SelectMany(next, select);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TNext, TOut>(Func<Unit, Task<Result<TNext>>> next, Func<Unit, TNext, TOut> select) =>
            await (await task.ConfigureAwait(false)).SelectMany(next, select).ConfigureAwait(false);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TOut>(Func<Unit, Task<Result>> next, Func<Unit, Unit, TOut> select) =>
            await (await task.ConfigureAwait(false)).SelectMany(next, select).ConfigureAwait(false);
    }

    extension<T>(Task<Result<T>> task)
    {
        /// <inheritdoc cref="Result{T}.Map"/>
        public async Task<Result<TOut>> MapAsync<TOut>(Func<T, TOut> map) => (await task.ConfigureAwait(false)).Map(map);

        /// <inheritdoc cref="Result{T}.MapAsync"/>
        public async Task<Result<TOut>> MapAsync<TOut>(Func<T, Task<TOut>> map) =>
            await (await task.ConfigureAwait(false)).MapAsync(map).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T}.MapError"/>
        public async Task<Result<T>> MapErrorAsync(Func<Error, Error> map) => (await task.ConfigureAwait(false)).MapError(map);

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

        /// <inheritdoc cref="Result{T}.EnsureAsync(Func{T, Task{bool}}, Error)"/>
        public async Task<Result<T>> EnsureAsync(Func<T, Task<bool>> condition, Error error) =>
            await (await task.ConfigureAwait(false)).EnsureAsync(condition, error).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T}.EnsureAsync(Func{T, Task{bool}}, Func{T, Error})"/>
        public async Task<Result<T>> EnsureAsync(Func<T, Task<bool>> condition, Func<T, Error> error) =>
            await (await task.ConfigureAwait(false)).EnsureAsync(condition, error).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T}.Ensure(Func{T, Result})"/>
        public async Task<Result<T>> EnsureAsync(Func<T, Result> check) => (await task.ConfigureAwait(false)).Ensure(check);

        /// <inheritdoc cref="Result{T}.EnsureAsync(Func{T, Task{Result}})"/>
        public async Task<Result<T>> EnsureAsync(Func<T, Task<Result>> check) =>
            await (await task.ConfigureAwait(false)).EnsureAsync(check).ConfigureAwait(false);

        /// <inheritdoc cref="Result{T}.Match"/>
        public async Task<TOut> MatchAsync<TOut>(Func<T, TOut> onSuccess, Func<Error, TOut> onFailure) =>
            (await task.ConfigureAwait(false)).Match(onSuccess, onFailure);

        /// <inheritdoc cref="Result{T}.Tap"/>
        public async Task<Result<T>> TapAsync(Action<T> action) => (await task.ConfigureAwait(false)).Tap(action);

        /// <summary>Runs the asynchronous action with the value of a success, for logging, events and the like; the result is passed on.</summary>
        public async Task<Result<T>> TapAsync(Func<T, Task> action)
        {
            Result<T> result = await task.ConfigureAwait(false);
            if (result.TryGetValue(out T? value, out _))
            {
                await action(value).ConfigureAwait(false);
            }

            return result;
        }

        /// <inheritdoc cref="Result{T}.TapError"/>
        public async Task<Result<T>> TapErrorAsync(Action<Error> action) => (await task.ConfigureAwait(false)).TapError(action);

        /// <inheritdoc cref="Result{T}.WithoutValue"/>
        public async Task<Result> WithoutValueAsync() => (await task.ConfigureAwait(false)).WithoutValue();

        /// <inheritdoc cref="CreatedAtExtensions.CreatedAt{T}(Result{T}, Func{T, string})"/>
        public async Task<Result<Created<T>>> CreatedAtAsync(Func<T, string> address) =>
            (await task.ConfigureAwait(false)).CreatedAt(address);

        /// <summary>The <c>select</c> of a query expression.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> Select<TOut>(Func<T, TOut> select) => (await task.ConfigureAwait(false)).Select(select);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TNext, TOut>(Func<T, Result<TNext>> next, Func<T, TNext, TOut> select) =>
            (await task.ConfigureAwait(false)).SelectMany(next, select);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TOut>(Func<T, Result> next, Func<T, Unit, TOut> select) =>
            (await task.ConfigureAwait(false)).SelectMany(next, select);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TNext, TOut>(Func<T, Task<Result<TNext>>> next, Func<T, TNext, TOut> select) =>
            await (await task.ConfigureAwait(false)).SelectMany(next, select).ConfigureAwait(false);

        /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public async Task<Result<TOut>> SelectMany<TOut>(Func<T, Task<Result>> next, Func<T, Unit, TOut> select) =>
            await (await task.ConfigureAwait(false)).SelectMany(next, select).ConfigureAwait(false);
    }
}
