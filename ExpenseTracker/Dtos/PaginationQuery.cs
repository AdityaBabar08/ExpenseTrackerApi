using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

// Query string parameters shared by every list endpoint: ?page=1&pageSize=20
public record PaginationQuery(
    [Range(1, PaginationQuery.MaxPage)] int Page = 1,
    [Range(1, PaginationQuery.MaxPageSize)] int PageSize = 20)
{
    public const int MaxPageSize = 100;

    // Keeps the number of skipped rows within an int.
    public const int MaxPage = int.MaxValue / MaxPageSize;
}
