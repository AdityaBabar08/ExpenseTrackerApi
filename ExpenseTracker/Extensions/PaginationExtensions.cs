using ExpenseTracker.Dtos;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Extensions;

public static class PaginationExtensions
{
    // Order the query by something unique first, otherwise rows can repeat or go missing between pages.
    public static async Task<PagedResponseDto<T>> ToPagedResponseAsync<T>(this IQueryable<T> query, PaginationQuery pagination, CancellationToken cancellationToken)
    {
        var page = pagination.Page ?? 1;
        var pageSize = pagination.PageSize ?? PaginationQuery.DefaultPageSize;

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponseDto<T>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
        };
    }
}
