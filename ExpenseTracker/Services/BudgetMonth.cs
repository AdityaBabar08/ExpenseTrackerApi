namespace ExpenseTracker.Services;

// Budget months start at midnight UTC on the 1st, like the whole UTC days in /expenses/summary.
public static class BudgetMonth
{
    public const string Format = "yyyy-MM";

    public static DateOnly Current(TimeProvider timeProvider)
    {
        var now = timeProvider.GetUtcNow();
        return new DateOnly(now.Year, now.Month, 1);
    }

    // From is included in the month and Before is not.
    public static (DateTime From, DateTime Before) ToUtcRange(DateOnly monthStart) =>
        (monthStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
         monthStart.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
}
