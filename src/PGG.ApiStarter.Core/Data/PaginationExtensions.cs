using Microsoft.EntityFrameworkCore;

namespace PGG.ApiStarter.Core.Data;

/// <summary>
/// Immutable paged result returned by <see cref="PaginationExtensions.PaginateAsync{T}"/>.
/// </summary>
/// <typeparam name="T">Item type.</typeparam>
/// <param name="Items">Items on the requested page.</param>
/// <param name="PageNumber">Normalized 1-based page number.</param>
/// <param name="PageSize">Clamped page size applied to the query.</param>
/// <param name="TotalCount">Total number of matching rows across all pages.</param>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int PageNumber,
    int PageSize,
    int TotalCount)
{
    /// <summary>Gets the total number of pages available for <see cref="TotalCount"/> and <see cref="PageSize"/>.</summary>
    public int TotalPages =>
        TotalCount <= 0 || PageSize <= 0
            ? 0
            : (int)(((long)TotalCount + PageSize - 1) / PageSize);

    /// <summary>
    /// Gets a value indicating whether a prior page exists when <see cref="TotalCount"/> is non-zero
    /// (including when <see cref="PageNumber"/> exceeds <see cref="TotalPages"/> so clients can navigate back).
    /// </summary>
    public bool HasPreviousPage => PageNumber > 1 && TotalPages > 0;

    /// <summary>Gets a value indicating whether another page exists after <see cref="PageNumber"/>.</summary>
    public bool HasNextPage => PageNumber < TotalPages;
}

/// <summary>Safe, bounded EF Core pagination helpers.</summary>
public static class PaginationExtensions
{
    /// <summary>Default upper bound enforced on <c>pageSize</c>.</summary>
    public const int DefaultMaxPageSize = 100;

    /// <summary>
    /// Executes a bounded count + page query against <paramref name="query"/>.
    /// <paramref name="pageNumber"/> values below <c>1</c> normalize to <c>1</c>;
    /// <paramref name="pageSize"/> is clamped to <c>[1, maxPageSize]</c>.
    /// Note that <c>CountAsync</c> and <c>ToListAsync</c> execute as two separate queries unless wrapped
    /// in a snapshot/repeatable-read transaction by the caller.
    /// </summary>
    /// <typeparam name="T">Query element type.</typeparam>
    /// <param name="query">Ordered source query.</param>
    /// <param name="pageNumber">Requested 1-based page number.</param>
    /// <param name="pageSize">Requested number of items per page.</param>
    /// <param name="maxPageSize">Maximum permitted items per page (defaults to <see cref="DefaultMaxPageSize"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="PagedResult{T}"/> containing page items and metadata.</returns>
    public static async Task<PagedResult<T>> PaginateAsync<T>(
        this IQueryable<T> query,
        int pageNumber,
        int pageSize,
        int maxPageSize = DefaultMaxPageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPageSize, 1);

        int safePage = pageNumber < 1 ? 1 : pageNumber;
        int safePageSize = Math.Clamp(pageSize, 1, maxPageSize);

        int totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        long offset = (long)(safePage - 1) * safePageSize;
        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<T>(Array.Empty<T>(), safePage, safePageSize, totalCount);
        }

        List<T> items = await query
            .Skip((int)offset)
            .Take(safePageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new PagedResult<T>(items, safePage, safePageSize, totalCount);
    }
}
