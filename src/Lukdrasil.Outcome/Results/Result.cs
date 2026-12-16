using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace Lukdrasil.Outcome;

/// <summary>The outcome of an operation without a value: a success or an <see cref="Outcome.Error"/>.</summary>
/// <remarks>
/// This is a C# union of <see cref="Unit"/> and <see cref="Outcome.Error"/>: <c>if (result is Error error) return error;</c>.
/// The default value is a failure.
/// </remarks>
[Union]
[JsonConverter(typeof(NotSerializableConverter))]
public readonly record struct Result : IResult, IEndpointMetadataProvider, Result.IUnionMembers
{
    private readonly bool _isSuccess;
    private readonly Error? _error;

    private Result(bool isSuccess, Error? error)
    {
        _isSuccess = isSuccess;
        _error = error;
    }

    /// <summary>Whether the operation succeeded.</summary>
    public bool IsSuccess => _isSuccess;

    /// <summary>The error of a failure.</summary>
    /// <exception cref="InvalidOperationException">The result is a success.</exception>
    public Error Error => _isSuccess ? throw ResultGuard.NoError() : ErrorOrDefault;

    private Error ErrorOrDefault => _error ?? Error.Uninitialized;

    /// <summary>Creates a success.</summary>
    public static Result Success() => new(true, null);

    /// <summary>Creates a success with a value.</summary>
    public static Result<T> Success<T>(T value) => Result<T>.Success(value);

    /// <summary>Creates a failure.</summary>
    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(false, error);
    }

    /// <summary>
    /// Succeeds when every result succeeds. A single error is passed on as it is. Several validation errors are merged into one; any other
    /// error wins over them, the first one first. An error type of your own is never merged, because it may define its own response.
    /// </summary>
    public static Result Combine(params ReadOnlySpan<Result> results)
    {
        List<InvalidError> invalid = [];
        foreach (Result result in results)
        {
            if (result._isSuccess)
            {
                continue;
            }

            if (result.ErrorOrDefault is not InvalidError { Fields.Count: > 0 } error || error.GetType() != typeof(InvalidError))
            {
                return result;
            }

            invalid.Add(error);
        }

        return invalid switch
        {
            [] => Success(),
            [InvalidError only] => Failure(only),
            _ => Failure(Error.Merge(invalid)),
        };
    }

    /// <inheritdoc cref="Combine(ReadOnlySpan{Result})"/>
    public static Result Combine(IEnumerable<Result> results)
    {
        ReadOnlySpan<Result> all = [.. results];
        return Combine(all);
    }

    /// <summary>
    /// Makes a list of the values of successes. Reports the field errors of all the results at once; any other error wins over them, the first
    /// one first.
    /// </summary>
    /// <example><code>Result.Combine(request.Lines.Select(Line.Create))</code></example>
    public static Result<IReadOnlyList<T>> Combine<T>(IEnumerable<Result<T>> results)
    {
        Result<T>[] all = [.. results];
        return Combine(all.Select(result => result.WithoutValue())).Map<IReadOnlyList<T>>(() => Array.ConvertAll(all, result => result.Value));
    }

    /// <summary>
    /// Makes one value from the values of successes. Reports the field errors of all the results at once; any other error wins over them,
    /// the first one first.
    /// </summary>
    /// <example><code>Result.Combine(Email.Create(email), Name.Create(name), (e, n) => new User(e, n))</code></example>
    public static Result<TOut> Combine<T1, T2, TOut>(Result<T1> first, Result<T2> second, Func<T1, T2, TOut> create) =>
        Combine(first.WithoutValue(), second.WithoutValue())
            .Bind(() => Result<TOut>.Success(create(first.Value, second.Value)));

    /// <inheritdoc cref="Combine{T1, T2, TOut}"/>
    public static Result<TOut> Combine<T1, T2, T3, TOut>(
        Result<T1> first, Result<T2> second, Result<T3> third, Func<T1, T2, T3, TOut> create) =>
        Combine(first.WithoutValue(), second.WithoutValue(), third.WithoutValue())
            .Bind(() => Result<TOut>.Success(create(first.Value, second.Value, third.Value)));

    /// <inheritdoc cref="Combine{T1, T2, TOut}"/>
    public static Result<TOut> Combine<T1, T2, T3, T4, TOut>(
        Result<T1> first, Result<T2> second, Result<T3> third, Result<T4> fourth, Func<T1, T2, T3, T4, TOut> create) =>
        Combine(first.WithoutValue(), second.WithoutValue(), third.WithoutValue(), fourth.WithoutValue())
            .Bind(() => Result<TOut>.Success(create(first.Value, second.Value, third.Value, fourth.Value)));

    /// <summary>Wraps an error in a failure.</summary>
    public static implicit operator Result(Error error) => Failure(error);

    /// <summary>Converts from the generic form, so a helper written for <see cref="Result{T}"/> also serves results without a value.</summary>
    public static implicit operator Result(Result<Unit> result) => result.Bind(_ => Success());

    /// <summary>Converts to the generic form.</summary>
    public static implicit operator Result<Unit>(Result result) => result.Bind(() => Result<Unit>.Success(default));

    /// <summary>
    /// Whether this result is the failure with this error. <see langword="null"/> stands for the default value, a failure nobody created.
    /// </summary>
    // Code generated for endpoints (the Request Delegate Generator of Native AOT) checks result == null. Without this operator null would
    // become an Error and the conversion would throw.
    public static bool operator ==(Result result, Error? error) => error is null ? result.Equals(default(Result)) : result.Equals(Failure(error));

    /// <inheritdoc cref="op_Equality(Result, Error?)"/>
    public static bool operator !=(Result result, Error? error) => !(result == error);

    /// <summary>Gets the error of a failure.</summary>
    /// <example><code>if (step.IsFailure(out var error)) return error;</code></example>
    public bool IsFailure([NotNullWhen(true)] out Error? error)
    {
        error = _isSuccess ? null : ErrorOrDefault;
        return !_isSuccess;
    }

    /// <summary>Returns the result of the matching function.</summary>
    public TOut Match<TOut>(Func<TOut> onSuccess, Func<Error, TOut> onFailure) =>
        _isSuccess ? onSuccess() : onFailure(ErrorOrDefault);

    /// <summary>Runs the next operation after a success; a failure is passed on.</summary>
    public Result Bind(Func<Result> next) => _isSuccess ? next() : this;

    /// <summary>Runs the next operation after a success; a failure is passed on.</summary>
    public Result<TOut> Bind<TOut>(Func<Result<TOut>> next) => _isSuccess ? next() : ErrorOrDefault;

    /// <summary>Runs the next operation after a success; a failure is passed on.</summary>
    public async Task<Result> BindAsync(Func<Task<Result>> next) => _isSuccess ? await next().ConfigureAwait(false) : this;

    /// <summary>Runs the next operation after a success; a failure is passed on.</summary>
    public async Task<Result<TOut>> BindAsync<TOut>(Func<Task<Result<TOut>>> next) =>
        _isSuccess ? await next().ConfigureAwait(false) : ErrorOrDefault;

    /// <summary>Makes a value after a success; a failure is passed on.</summary>
    /// <example><code>check.Map(() => order)</code></example>
    public Result<TOut> Map<TOut>(Func<TOut> map) => _isSuccess ? Result<TOut>.Success(map()) : ErrorOrDefault;

    /// <summary>Changes the error of a failure; a success is passed on.</summary>
    public Result MapError(Func<Error, Error> map) => _isSuccess ? this : Failure(map(ErrorOrDefault));

    /// <summary>Fails with the error when the condition does not hold; a failure is passed on.</summary>
    public Result Ensure(Func<bool> condition, Error error) => !_isSuccess || condition() ? this : Failure(error);

    /// <summary>Runs the action after a success, for logging and the like; the result is passed on.</summary>
    public Result Tap(Action action)
    {
        if (_isSuccess)
        {
            action();
        }

        return this;
    }

    /// <summary>Runs the action with the error of a failure, for logging and the like; the result is passed on.</summary>
    public Result TapError(Action<Error> action)
    {
        if (!_isSuccess)
        {
            action(ErrorOrDefault);
        }

        return this;
    }

    /// <summary>The <c>select</c> of a query expression.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<TOut> Select<TOut>(Func<Unit, TOut> select) => ((Result<Unit>)this).Map(select);

    /// <summary>The next <c>from</c> of a query expression.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<TOut> SelectMany<TNext, TOut>(Func<Unit, Result<TNext>> next, Func<Unit, TNext, TOut> select) =>
        ((Result<Unit>)this).SelectMany(next, select);

    /// <inheritdoc cref="SelectMany{TNext, TOut}(Func{Unit, Result{TNext}}, Func{Unit, TNext, TOut})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Result<TOut> SelectMany<TOut>(Func<Unit, Result> next, Func<Unit, Unit, TOut> select) =>
        ((Result<Unit>)this).SelectMany(next, select);

    /// <inheritdoc cref="SelectMany{TNext, TOut}(Func{Unit, Result{TNext}}, Func{Unit, TNext, TOut})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<Result<TOut>> SelectMany<TNext, TOut>(Func<Unit, Task<Result<TNext>>> next, Func<Unit, TNext, TOut> select) =>
        ((Result<Unit>)this).SelectMany(next, select);

    /// <inheritdoc cref="SelectMany{TNext, TOut}(Func{Unit, Result{TNext}}, Func{Unit, TNext, TOut})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<Result<TOut>> SelectMany<TOut>(Func<Unit, Task<Result>> next, Func<Unit, Unit, TOut> select) =>
        ((Result<Unit>)this).SelectMany(next, select);

    /// <inheritdoc/>
    public override string ToString() => _isSuccess ? "Success" : $"Failure({ErrorOrDefault})";

    Task IResult.ExecuteAsync(HttpContext httpContext) =>
        _isSuccess ? HttpAnswer.WriteValueAsync(default(Unit), httpContext) : HttpAnswer.WriteErrorAsync(ErrorOrDefault, httpContext);

    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) =>
        EndpointDescription.Describe<Unit>(method, builder);

    object? IUnionMembers.Value => _isSuccess ? default(Unit) : ErrorOrDefault;

    bool IUnionMembers.TryGetValue(out Unit value)
    {
        value = default;
        return _isSuccess;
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
        static Result Create(Unit value) => Success();

        /// <summary>Compiler contract.</summary>
        static Result Create(Error value) => Failure(value);

        /// <summary>Compiler contract.</summary>
        object? Value { get; }

        /// <summary>Compiler contract.</summary>
        bool TryGetValue(out Unit value);

        /// <summary>Compiler contract.</summary>
        bool TryGetValue(out Error value);
    }
}
