namespace Shortener.Core.Common;

public class Result
{
    protected Result(Error? error) => ErrorValue = error;

    public bool IsSuccess => ErrorValue is null;

    public bool IsFailure => !IsSuccess;

    public Error Error => ErrorValue ?? throw new InvalidOperationException("A successful result has no error.");

    protected Error? ErrorValue { get; }

    public static Result Success() => new(null);

    public static Result Failure(Error error) => new(error);

    public static Result<T> Success<T>(T value) => Result<T>.Success(value);

    public static Result<T> Failure<T>(Error error) => Result<T>.Failure(error);
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value)
        : base(null) => _value = value;

    private Result(Error error)
        : base(error)
    {
    }

    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("A failed result has no value.");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(Error error) => new(error);
}
