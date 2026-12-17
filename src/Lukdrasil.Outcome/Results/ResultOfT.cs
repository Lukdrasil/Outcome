using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace Lukdrasil.Outcome;

/// <summary>The outcome of an operation: a value or an <see cref="Outcome.Error"/>.</summary>
/// <remarks>
/// A value or an error converts implicitly, so a method can simply <c>return user;</c> or <c>return UserErrors.NotFound;</c>.
/// This is a C# union of <typeparamref name="T"/> and <see cref="Outcome.Error"/>. The default value is a failure.
/// </remarks>
/// <typeparam name="T">The type of the value.</typeparam>
[Union]
[JsonConverter(typeof(NotSerializableConverter))]
public readonly record struct Result<T> : IResult, IEndpointMetadataProvider, IOutcome, Result<T>.IUnionMembers
{
    private readonly bool _isSuccess;
    private readonly T? _value;
    private readonly Error? _error;

    private Result(bool isSuccess, T? value, Error? error)
    {
        _isSuccess = isSuccess;
        _value = value;
        _error = error;
    }

    /// <summary>Whether the operation succeeded.</summary>
    public bool IsSuccess => _isSuccess;

    /// <summary>The value of a success.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure.</exception>
    public T Value => _isSuccess ? _value! : throw ResultGuard.NoValue(ErrorOrDefault);

    /// <summary>The error of a failure.</summary>
    /// <exception cref="InvalidOperationException">The result is a success.</exception>
    public Error Error => _isSuccess ? throw ResultGuard.NoError<T>() : ErrorOrDefault;

    private Error ErrorOrDefault => _error ?? Error.Uninitialized;

    /// <summary>Creates a success.</summary>
    public static Result<T> Success(T value) => new(true, value, null);

    /// <summary>Creates a failure.</summary>
    public static Result<T> Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(false, default, error);
    }

    /// <summary>Wraps a value in a success.</summary>
    public static implicit operator Result<T>(T value) => Success(value);

    /// <summary>Wraps an error in a failure.</summary>
    public static implicit operator Result<T>(Error error) => Failure(error);

    /// <inheritdoc cref="Result.op_Equality(Result, Error?)"/>
    // See Result: generated endpoint code checks result == null.
    public static bool operator ==(Result<T> result, Error? error) => error is not null && result.Equals(Failure(error));

    /// <inheritdoc cref="Result.op_Equality(Result, Error?)"/>
    public static bool operator !=(Result<T> result, Error? error) => !(result == error);

    /// <inheritdoc cref="Result.op_Equality(Result, Error?)"/>
    public static bool operator ==(Error? error, Result<T> result) => result == error;

    /// <inheritdoc cref="Result.op_Equality(Result, Error?)"/>
    public static bool operator !=(Error? error, Result<T> result) => !(result == error);

    /// <summary>Whether both are successes with equal values, or failures with equal errors. The default value equals a failure with its error.</summary>
    public bool Equals(Result<T> other) =>
        _isSuccess == other._isSuccess &&
        (_isSuccess ? EqualityComparer<T>.Default.Equals(_value, other._value) : ErrorOrDefault.Equals(other.ErrorOrDefault));

    /// <inheritdoc/>
    public override int GetHashCode() => _isSuccess ? HashCode.Combine(_value) : ErrorOrDefault.GetHashCode();

    /// <inheritdoc cref="Result.IsFailure"/>
    public bool IsFailure([NotNullWhen(true)] out Error? error)
    {
        error = _isSuccess ? null : ErrorOrDefault;
        return !_isSuccess;
    }

    /// <summary>Gets the value of a success or the error of a failure.</summary>
    /// <example><code>if (!result.TryGetValue(out var user, out var error)) return error;</code></example>
    public bool TryGetValue([MaybeNullWhen(false)] out T value, [NotNullWhen(false)] out Error? error)
    {
        value = _value;
        error = _isSuccess ? null : ErrorOrDefault;
        return _isSuccess;
    }

    /// <summary>Returns the result of the matching function.</summary>
    public TOut Match<TOut>(Func<T, TOut> onSuccess, Func<Error, TOut> onFailure) =>
        _isSuccess ? onSuccess(_value!) : onFailure(ErrorOrDefault);

    /// <summary>Changes the value of a success; a failure is passed on.</summary>
    public Result<TOut> Map<TOut>(Func<T, TOut> map) =>
        _isSuccess ? Result<TOut>.Success(map(_value!)) : ErrorOrDefault;

    /// <summary>Changes the error of a failure; a success is passed on.</summary>
    public Result<T> MapError(Func<Error, Error> map) => _isSuccess ? this : Failure(map(ErrorOrDefault));

    /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
    public Result<TOut> Bind<TOut>(Func<T, Result<TOut>> next) => _isSuccess ? next(_value!) : ErrorOrDefault;

    /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
    public Result Bind(Func<T, Result> next) => _isSuccess ? next(_value!) : ErrorOrDefault;

    /// <summary>Changes the value of a success with asynchronous work; a failure is passed on.</summary>
    public async Task<Result<TOut>> MapAsync<TOut>(Func<T, Task<TOut>> map) =>
        _isSuccess ? Result<TOut>.Success(await map(_value!).ConfigureAwait(false)) : ErrorOrDefault;

    /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
    public async Task<Result<TOut>> BindAsync<TOut>(Func<T, Task<Result<TOut>>> next) =>
        _isSuccess ? await next(_value!).ConfigureAwait(false) : ErrorOrDefault;

    /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
    public async Task<Result> BindAsync(Func<T, Task<Result>> next) =>
        _isSuccess ? await next(_value!).ConfigureAwait(false) : ErrorOrDefault;

    /// <summary>Fails with the error when the value does not meet the condition; a failure is passed on.</summary>
    /// <example><code>order.Ensure(o => !o.IsShipped, OrderErrors.Shipped)</code></example>
    public Result<T> Ensure(Func<T, bool> condition, Error error) => !_isSuccess || condition(_value!) ? this : Failure(error);

    /// <summary>Fails with an error made from the value when the value does not meet the condition; a failure is passed on.</summary>
    public Result<T> Ensure(Func<T, bool> condition, Func<T, Error> error) =>
        !_isSuccess || condition(_value!) ? this : Failure(error(_value!));

    /// <summary>Fails with the error of the check; a failure is passed on. The value stays.</summary>
    /// <example><code>order.Ensure(CheckQuota)</code></example>
    public Result<T> Ensure(Func<T, Result> check)
    {
        if (!_isSuccess)
        {
            return this;
        }

        Result checked_ = check(_value!);
        return checked_.IsSuccess ? this : checked_.Error;
    }

    /// <summary>Fails with the error when the value does not meet the asynchronous condition; a failure is passed on.</summary>
    /// <example><code>user.EnsureAsync(u => users.IsEmailFreeAsync(u.Email), UserErrors.EmailTaken)</code></example>
    public async Task<Result<T>> EnsureAsync(Func<T, Task<bool>> condition, Error error) =>
        !_isSuccess || await condition(_value!).ConfigureAwait(false) ? this : Failure(error);

    /// <summary>Fails with an error made from the value when the value does not meet the asynchronous condition; a failure is passed on.</summary>
    public async Task<Result<T>> EnsureAsync(Func<T, Task<bool>> condition, Func<T, Error> error) =>
        !_isSuccess || await condition(_value!).ConfigureAwait(false) ? this : Failure(error(_value!));

    /// <summary>Fails with the error of the asynchronous check; a failure is passed on. The value stays.</summary>
    public async Task<Result<T>> EnsureAsync(Func<T, Task<Result>> check)
    {
        if (!_isSuccess)
        {
            return this;
        }

        Result checked_ = await check(_value!).ConfigureAwait(false);
        return checked_.IsSuccess ? this : checked_.Error;
    }

    /// <summary>Runs the action with the value of a success, for logging and the like; the result is passed on.</summary>
    public Result<T> Tap(Action<T> action)
    {
        if (_isSuccess)
        {
            action(_value!);
        }

        return this;
    }

    /// <summary>Runs the action with the error of a failure, for logging and the like; the result is passed on.</summary>
    public Result<T> TapError(Action<Error> action)
    {
        if (!_isSuccess)
        {
            action(ErrorOrDefault);
        }

        return this;
    }

    /// <summary>Runs the asynchronous action with the value of a success, for logging, events and the like; the result is passed on.</summary>
    public async Task<Result<T>> TapAsync(Func<T, Task> action)
    {
        if (_isSuccess)
        {
            await action(_value!).ConfigureAwait(false);
        }

        return this;
    }

    /// <summary>Runs the asynchronous action with the error of a failure; the result is passed on.</summary>
    public async Task<Result<T>> TapErrorAsync(Func<Error, Task> action)
    {
        if (!_isSuccess)
        {
            await action(ErrorOrDefault).ConfigureAwait(false);
        }

        return this;
    }

    /// <summary>An asynchronous action here would run unawaited, as <c>async void</c>.</summary>
    [Obsolete("Nothing would await this action. Use TapAsync.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<T> Tap(Func<T, Task> action) => throw new NotSupportedException();

    /// <summary>An asynchronous action here would run unawaited, as <c>async void</c>.</summary>
    [Obsolete("Nothing would await this action. Use TapErrorAsync.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<T> TapError(Func<Error, Task> action) => throw new NotSupportedException();

    /// <summary>The <c>select</c> of a query expression: <see cref="Map"/> under the name the compiler looks for.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<TOut> Select<TOut>(Func<T, TOut> select) => Map(select);

    /// <summary>The next <c>from</c> of a query expression. A failure ends the query.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<TOut> SelectMany<TNext, TOut>(Func<T, Result<TNext>> next, Func<T, TNext, TOut> select)
    {
        if (!_isSuccess)
        {
            return Result<TOut>.Failure(ErrorOrDefault);
        }

        return next(_value!).TryGetValue(out TNext? result, out Error? error)
            ? Result<TOut>.Success(select(_value!, result))
            : Result<TOut>.Failure(error);
    }

    /// <inheritdoc cref="SelectMany{TNext, TOut}(Func{T, Result{TNext}}, Func{T, TNext, TOut})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<TOut> SelectMany<TOut>(Func<T, Result> next, Func<T, Unit, TOut> select)
    {
        if (!_isSuccess)
        {
            return Result<TOut>.Failure(ErrorOrDefault);
        }

        return next(_value!).IsFailure(out Error? error)
            ? Result<TOut>.Failure(error)
            : Result<TOut>.Success(select(_value!, default));
    }

    /// <inheritdoc cref="SelectMany{TNext, TOut}(Func{T, Result{TNext}}, Func{T, TNext, TOut})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<Result<TOut>> SelectMany<TNext, TOut>(Func<T, Task<Result<TNext>>> next, Func<T, TNext, TOut> select) =>
        BindAsync(value => next(value).MapAsync(result => select(value, result)));

    /// <inheritdoc cref="SelectMany{TNext, TOut}(Func{T, Result{TNext}}, Func{T, TNext, TOut})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<Result<TOut>> SelectMany<TOut>(Func<T, Task<Result>> next, Func<T, Unit, TOut> select) =>
        BindAsync(value => next(value).Select(done => select(value, done)));

    /// <summary>The same outcome without the value, for example to <see cref="Result.Combine(ReadOnlySpan{Result})"/> it with others.</summary>
    public Result WithoutValue() => _isSuccess ? Result.Success() : Result.Failure(ErrorOrDefault);

    /// <inheritdoc/>
    public override string ToString() => _isSuccess ? $"Success({_value})" : $"Failure({ErrorOrDefault})";

    Task IResult.ExecuteAsync(HttpContext httpContext) =>
        _isSuccess ? HttpAnswer.WriteValueAsync(_value!, httpContext) : HttpAnswer.WriteErrorAsync(ErrorOrDefault, httpContext);

    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) =>
        EndpointDescription.Describe<T>(method, builder);

    object? IOutcome.Value => _value;

    Error IOutcome.Error => ErrorOrDefault;

    object? IUnionMembers.Value => _isSuccess ? _value : ErrorOrDefault;

    bool IUnionMembers.TryGetValue(out T value)
    {
        value = _value!;
        return _isSuccess && _value is not null;
    }

    bool IUnionMembers.TryGetValue(out Error value)
    {
        value = ErrorOrDefault;
        return !_isSuccess;
    }

    /// <summary>The contract the C# compiler uses for union patterns and conversions. Not meant to be called.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface IUnionMembers
    {
        /// <summary>Compiler contract.</summary>
        static Result<T> Create(T value) => Success(value);

        /// <summary>Compiler contract.</summary>
        static Result<T> Create(Error value) => Failure(value);

        /// <summary>Compiler contract.</summary>
        object? Value { get; }

        /// <summary>Compiler contract.</summary>
        bool TryGetValue(out T value);

        /// <summary>Compiler contract.</summary>
        bool TryGetValue(out Error value);
    }
}
