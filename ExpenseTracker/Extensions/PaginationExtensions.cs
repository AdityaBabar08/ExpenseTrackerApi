using ExpenseTracker.Dtos;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Extensions;

public static class PaginationExtensions
{
    // Order the query by something unique first, otherwise rows can repeat or go missing between pages.
    public static async Task<PagedResponseDto<T>> ToPagedResponseAsync<T>(this IQueryable<T> query, PaginationQuery pagination, CancellationToken cancellationToken)
    {
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((pagination.Page - 1) * pagination.PageSize)
            .Take(pagination.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponseDto<T>
        {
            Items = items,
            Page = pagination.Page,
            PageSize = pagination.PageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pagination.PageSize)
        };
    }
}
