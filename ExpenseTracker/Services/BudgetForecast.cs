using ExpenseTracker.Dtos;

namespace ExpenseTracker.Services;

public static class BudgetForecast
{
    // On the first days of a month, a single purchase would give an absurd forecast.
    public const int FirstDay = 3;

    // spent is everything dated in this month, and spentToDate is the part dated today or earlier.
    // Expenses dated later this month are already known, so they count towards the total but not towards the daily pace.
    public static BudgetForecastDto? Calculate(decimal monthlyLimit, decimal spent, decimal spentToDate, DateOnly today)
    {
        if (today.Day < FirstDay)
            return null;

        var daysLeft = DateTime.DaysInMonth(today.Year, today.Month) - today.Day;

        return new BudgetForecastDto
        {
            DailyAverage = Math.Round(spentToDate / today.Day, 2),
            ProjectedSpent = Math.Round(spent + spentToDate * daysLeft / today.Day, 2),
            ExceedsOn = ExceedsOn(monthlyLimit - spent, spentToDate, today, daysLeft)
        };
    }

    private static DateOnly? ExceedsOn(decimal remaining, decimal spentToDate, DateOnly today, int daysLeft)
    {
        if (remaining < 0 || spentToDate == 0)
            return null;

        // The same as remaining / daily average, but without rounding the average first.
        // The extra day is because spending exactly the limit does not exceed it.
        var daysUntilExceeded = Math.Floor(remaining * today.Day / spentToDate) + 1;

        return daysUntilExceeded <= daysLeft ? today.AddDays((int)daysUntilExceeded) : null;
    }
}
