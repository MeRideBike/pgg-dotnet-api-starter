namespace PGG.ApiStarter.Core.Web;

/// <summary>
/// Uniform JSON API response envelope for consistent success and error contracts.
/// </summary>
/// <typeparam name="T">Payload type.</typeparam>
/// <param name="Success">Whether the operation succeeded.</param>
/// <param name="Data">Response payload when <see cref="Success"/> is <see langword="true"/>.</param>
/// <param name="Message">Optional human-readable status or error message.</param>
/// <param name="CorrelationId">Optional sanitized correlation identifier for support/log lookup.</param>
public sealed record ApiResponse<T>(
    bool Success,
    T? Data,
    string? Message = null,
    string? CorrelationId = null);

/// <summary>Factory helpers for creating <see cref="ApiResponse{T}"/> envelopes.</summary>
public static class ApiResponse
{
    /// <summary>Creates a successful <see cref="ApiResponse{T}"/>.</summary>
    public static ApiResponse<T> Ok<T>(T data, string? message = null, string? correlationId = null)
        => new(true, data, message, correlationId);

    /// <summary>Creates a failed <see cref="ApiResponse{T}"/> with no payload.</summary>
    public static ApiResponse<object?> Fail(string message, string? correlationId = null)
        => new(false, null, message, correlationId);

    /// <summary>Creates a typed failed <see cref="ApiResponse{T}"/>.</summary>
    public static ApiResponse<T> Fail<T>(string message, string? correlationId = null)
        => new(false, default, message, correlationId);
}
