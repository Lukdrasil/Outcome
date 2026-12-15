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
    /// Succeeds when every result succeeds. Validation errors are merged into one; any other error wins over them,
    /// the first one first.
    /// </summary>
    public static Result Combine(params ReadOnlySpan<Result> results)
    {
        List<FieldError>? fields = null;
        foreach (Result result in results)
        {
            if (result._isSuccess)
            {
                continue;
            }

            if (result.ErrorOrDefault is not InvalidError { Fields.Count: > 0 } invalid)
            {
                return result;
            }

            (fields ??= []).AddRange(invalid.Fields);
        }

        return fields is null ? Success() : Failure(Error.Validation(fields));
    }

    /// <summary>Wraps an error in a failure.</summary>
    public static implicit operator Result(Error error) => Failure(error);

    /// <summary>Converts from the generic form, so a helper written for <see cref="Result{T}"/> also serves results without a value.</summary>
    public static implicit operator Result(Result<Unit> result) => result.Bind(_ => Success());

    /// <summary>Converts to the generic form.</summary>
    public static implicit operator Result<Unit>(Result result) => result.Bind(() => Result<Unit>.Success(default));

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

    /// <summary>Changes the error of a failure; a success is passed on.</summary>
    public Result<Unit, TOut> MapError<TOut>(Func<Error, TOut> map) where TOut : notnull =>
        _isSuccess ? Result<Unit, TOut>.Success(default) : Result<Unit, TOut>.Failure(map(ErrorOrDefault));

    /// <inheritdoc/>
    public override string ToString() => _isSuccess ? "Success" : $"Failure({ErrorOrDefault})";

    Task IResult.ExecuteAsync(HttpContext httpContext) =>
        _isSuccess ? HttpAnswer.WriteValueAsync(default(Unit), httpContext) : HttpAnswer.WriteErrorAsync(ErrorOrDefault, httpContext);

    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) =>
        HttpAnswer.Describe<Unit, Error>(method, builder);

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
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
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
