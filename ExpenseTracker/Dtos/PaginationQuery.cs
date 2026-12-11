using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

// Query string parameters shared by every list endpoint: ?page=1&pageSize=20
// These are properties because validation attributes on record constructor parameters break the OpenAPI document.
public class PaginationQuery
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    // Keeps the number of skipped rows within an int.
    public const int MaxPage = int.MaxValue / MaxPageSize;

    // Nullable so that both are optional in the query string.
    [Range(1, MaxPage)]
    public int? Page { get; set; }

    [Range(1, MaxPageSize)]
    public int? PageSize { get; set; }
}
