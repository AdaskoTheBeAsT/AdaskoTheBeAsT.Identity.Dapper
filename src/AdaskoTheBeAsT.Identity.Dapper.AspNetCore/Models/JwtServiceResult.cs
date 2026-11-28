using System.Diagnostics.CodeAnalysis;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Models;

public sealed record JwtServiceResult<T>(
    JwtOperationStatus Status,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorDescription = null)
{
    public bool Succeeded => Status == JwtOperationStatus.Succeeded;

    [SuppressMessage(
        "Design",
        "MA0018:Do not declare static members on generic types",
        Justification = "Preserve the public factory API for constructing typed results.")]
    public static JwtServiceResult<T> Success(T value) =>
        new(JwtOperationStatus.Succeeded, value);

    [SuppressMessage(
        "Design",
        "MA0018:Do not declare static members on generic types",
        Justification = "Preserve the public factory API for constructing typed results.")]
    public static JwtServiceResult<T> Fail(
        JwtOperationStatus status,
        string errorCode,
        string? errorDescription = null) =>
        new(status, default, errorCode, errorDescription);
}
