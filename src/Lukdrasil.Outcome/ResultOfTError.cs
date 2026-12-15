using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;

namespace Lukdrasil.Outcome;

/// <summary>The outcome of an operation with its own error type. Use <see cref="Result{T}"/> when the error is an <see cref="Error"/>.</summary>
/// <remarks>
/// This is a C# union of <typeparamref name="T"/> and <typeparamref name="TError"/>. Use <see cref="Unit"/> as
/// <typeparamref name="T"/> when there is no value. The default value is a failure without an error.
/// </remarks>
/// <typeparam name="T">The type of the value.</typeparam>
/// <typeparam name="TError">The type of the error.</typeparam>
[Union]
[JsonConverter(typeof(NotSerializableConverter))]
public readonly record struct Result<T, TError> : IResult, IEndpointMetadataProvider, Result<T, TError>.IUnionMembers
    where TError : notnull
{
    private readonly State _state;
    private readonly T? _value;
    private readonly TError? _error;

    private Result(State state, T? value, TError? error)
    {
        _state = state;
        _value = value;
        _error = error;
    }

    private enum State : byte
    {
        Uninitialized,
        Success,
        Failure,
    }

    /// <summary>Whether the operation succeeded.</summary>
    public bool IsSuccess => _state == State.Success;

    /// <summary>The value of a success.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure.</exception>
    public T Value => IsSuccess ? _value! : throw ResultGuard.NoValue(_error);

    /// <summary>The error of a failure.</summary>
    /// <exception cref="InvalidOperationException">The result is a success, or was never assigned.</exception>
    public TError Error => _state switch
    {
        State.Failure => _error!,
        State.Success => throw ResultGuard.NoError(),
        _ => throw ResultGuard.Uninitialized(),
    };

    /// <summary>Creates a success.</summary>
    public static Result<T, TError> Success(T value) => new(State.Success, value, default);

    /// <summary>Creates a failure.</summary>
    public static Result<T, TError> Failure(TError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(State.Failure, default, error);
    }

    /// <summary>Wraps a value in a success.</summary>
    public static implicit operator Result<T, TError>(T value) => Success(value);

    /// <summary>Wraps an error in a failure.</summary>
    public static implicit operator Result<T, TError>(TError error) => Failure(error);

    /// <summary>Gets the value of a success or the error of a failure.</summary>
    /// <exception cref="InvalidOperationException">The result was never assigned.</exception>
    public bool TryGetValue([MaybeNullWhen(false)] out T value, [MaybeNullWhen(true)] out TError error)
    {
        value = _value;
        error = IsSuccess ? default : Error;
        return IsSuccess;
    }

    /// <summary>Returns the result of the matching function.</summary>
    public TOut Match<TOut>(Func<T, TOut> onSuccess, Func<TError, TOut> onFailure) =>
        IsSuccess ? onSuccess(_value!) : onFailure(Error);

    /// <summary>Changes the value of a success; a failure is passed on.</summary>
    public Result<TOut, TError> Map<TOut>(Func<T, TOut> map) =>
        IsSuccess ? Result<TOut, TError>.Success(map(_value!)) : Result<TOut, TError>.Failure(Error);

    /// <summary>Changes the error of a failure; a success is passed on.</summary>
    public Result<T, TOut> MapError<TOut>(Func<TError, TOut> map) where TOut : notnull =>
        IsSuccess ? Result<T, TOut>.Success(_value!) : Result<T, TOut>.Failure(map(Error));

    /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
    public Result<TOut, TError> Bind<TOut>(Func<T, Result<TOut, TError>> next) =>
        IsSuccess ? next(_value!) : Result<TOut, TError>.Failure(Error);

    /// <summary>Changes the value of a success with asynchronous work; a failure is passed on.</summary>
    public async Task<Result<TOut, TError>> MapAsync<TOut>(Func<T, Task<TOut>> map) =>
        IsSuccess ? Result<TOut, TError>.Success(await map(_value!).ConfigureAwait(false)) : Result<TOut, TError>.Failure(Error);

    /// <summary>Runs the next operation with the value; a failure is passed on.</summary>
    public async Task<Result<TOut, TError>> BindAsync<TOut>(Func<T, Task<Result<TOut, TError>>> next) =>
        IsSuccess ? await next(_value!).ConfigureAwait(false) : Result<TOut, TError>.Failure(Error);

    /// <summary>Fails with the error when the value does not meet the condition; a failure is passed on.</summary>
    public Result<T, TError> Ensure(Func<T, bool> condition, TError error) => Ensure(condition, _ => error);

    /// <summary>Fails with an error made from the value when the value does not meet the condition; a failure is passed on.</summary>
    public Result<T, TError> Ensure(Func<T, bool> condition, Func<T, TError> error) =>
        !IsSuccess || condition(_value!) ? this : Failure(error(_value!));

    /// <summary>Answers a success with 201, the address of the new resource and the value as the body.</summary>
    public Result<Created<T>, TError> CreatedAt(Func<T, string> address) =>
        Map(value => TypedResults.Created(address(value), value));

    /// <inheritdoc/>
    public override string ToString() => _state switch
    {
        State.Success => $"Success({_value})",
        State.Failure => $"Failure({_error})",
        _ => "Uninitialized",
    };

    Task IResult.ExecuteAsync(HttpContext httpContext) =>
        IsSuccess ? HttpAnswer.WriteValueAsync(_value!, httpContext) : HttpAnswer.WriteErrorAsync(Error, httpContext);

    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) =>
        HttpAnswer.Describe<T, TError>(method, builder);

    object? IUnionMembers.Value => IsSuccess ? _value : _error;

    bool IUnionMembers.TryGetValue(out T value)
    {
        value = _value!;
        return IsSuccess && _value is not null;
    }

    bool IUnionMembers.TryGetValue(out TError value)
    {
        value = _error!;
        return _state == State.Failure;
    }

    /// <summary>The contract the C# compiler uses for union patterns and conversions. Not meant to be called.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public interface IUnionMembers
    {
        /// <summary>Compiler contract.</summary>
        static Result<T, TError> Create(T value) => Success(value);

        /// <summary>Compiler contract.</summary>
        static Result<T, TError> Create(TError value) => Failure(value);

        /// <summary>Compiler contract.</summary>
        object? Value { get; }

        /// <summary>Compiler contract.</summary>
        bool TryGetValue(out T value);

        /// <summary>Compiler contract.</summary>
        bool TryGetValue(out TError value);
    }
}
