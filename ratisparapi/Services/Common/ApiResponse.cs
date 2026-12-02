namespace ratisparapi.Application.Common;

public sealed record ApiResponse<T>(bool Success, string Message, T? Data);

public static class ApiResponse
{
    public static ApiResponse<T> Ok<T>(T data, string message = "Operation completed successfully") => new(true, message, data);
    public static ApiResponse<object?> Ok(string message = "Operation completed successfully") => new(true, message, null);
}

/// <summary>Cursor-paginated result. The cursor is opaque to clients.</summary>
public sealed record CursorPage<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore)
{
    public static CursorPage<T> Empty { get; } = new([], null, false);
}

public sealed record PaginatedResponseDto<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore);
