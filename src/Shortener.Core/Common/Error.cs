namespace Shortener.Core.Common;

public enum ErrorType
{
    Validation,
    Conflict,
    NotFound,
    Gone,
    Unavailable
}

/// <summary>
/// A problem the caller can handle. Unexpected faults stay exceptions.
/// </summary>
public sealed record Error(ErrorType Type, string Code, string Detail)
{
    public static Error Validation(string code, string detail) => new(ErrorType.Validation, code, detail);

    public static Error Conflict(string code, string detail) => new(ErrorType.Conflict, code, detail);

    public static Error NotFound(string code, string detail) => new(ErrorType.NotFound, code, detail);

    public static Error Gone(string code, string detail) => new(ErrorType.Gone, code, detail);

    public static Error Unavailable(string code, string detail) => new(ErrorType.Unavailable, code, detail);
}
