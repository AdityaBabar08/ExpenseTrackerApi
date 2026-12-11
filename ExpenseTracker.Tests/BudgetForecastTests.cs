using ExpenseTracker.Services;

namespace ExpenseTracker.Tests;

// The calculation has no database or clock, so these tests do not need the API.
public class BudgetForecastTests
{
    [Theory]
    // 10 a day: 200 left lasts exactly 20 days, until the 30th, and the limit is passed on the 31st.
    [InlineData("2026-03-10", 300, 100, 100, 10, 310, "2026-03-31")]
    // Ending the month at exactly the limit does not exceed it.
    [InlineData("2026-03-10", 310, 100, 100, 10, 310, null)]
    [InlineData("2026-03-10", 309.99, 100, 100, 10, 310, "2026-03-31")]
    // The limit is used up today, so the next purchase passes it.
    [InlineData("2026-03-10", 100, 100, 100, 10, 310, "2026-03-11")]
    // Already over the limit.
    [InlineData("2026-03-10", 99, 100, 100, 10, 310, null)]
    // Nothing spent.
    [InlineData("2026-03-10", 100, 0, 0, 0, 0, null)]
    // 80 is planned for later this month. It counts once and is not repeated every 10 days.
    [InlineData("2026-03-10", 300, 180, 100, 10, 390, "2026-03-23")]
    // Only planned expenses, so there is no pace.
    [InlineData("2026-03-10", 100, 80, 0, 0, 80, null)]
    // An average that does not divide evenly is only rounded for display.
    [InlineData("2026-03-03", 100, 10, 10, 3.33, 103.33, "2026-03-31")]
    // Short months, with and without a leap day.
    [InlineData("2026-02-14", 1000, 140, 140, 10, 280, null)]
    [InlineData("2028-02-14", 1000, 140, 140, 10, 290, null)]
    // The last day of the month has no days left to forecast.
    [InlineData("2026-03-31", 310, 310, 310, 10, 310, null)]
    public void Calculate_ReturnsForecast(string today, decimal limit, decimal spent, decimal spentToDate, decimal dailyAverage, decimal projected, string? exceedsOn)
    {
        var forecast = BudgetForecast.Calculate(limit, spent, spentToDate, DateOnly.Parse(today));

        Assert.NotNull(forecast);
        Assert.Equal(dailyAverage, forecast.DailyAverage);
        Assert.Equal(projected, forecast.ProjectedSpent);
        Assert.Equal(exceedsOn is null ? null : DateOnly.Parse(exceedsOn), forecast.ExceedsOn);
    }

    [Theory]
    [InlineData("2026-03-01", false)]
    [InlineData("2026-03-02", false)]
    [InlineData("2026-03-03", true)]
    public void Calculate_FirstDaysOfTheMonth_HasNoForecast(string today, bool hasForecast)
    {
        var forecast = BudgetForecast.Calculate(100m, 50m, 50m, DateOnly.Parse(today));

        Assert.Equal(hasForecast, forecast is not null);
    }

    [Fact]
    public void Calculate_LargestLimitAndSmallestPace_DoesNotOverflow()
    {
        var forecast = BudgetForecast.Calculate(9999999999999999.99m, 0.01m, 0.01m, new DateOnly(2026, 3, 30));

        Assert.Null(forecast!.ExceedsOn);
    }
}
