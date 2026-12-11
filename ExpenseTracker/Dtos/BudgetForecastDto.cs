namespace ExpenseTracker.Dtos;

// What happens this month if the user keeps spending at the same pace.
public class BudgetForecastDto
{
    public decimal DailyAverage { get; set; }
    public decimal ProjectedSpent { get; set; }

    // The day the limit is expected to be passed. Null when it is not expected this month, or has already happened.
    public DateOnly? ExceedsOn { get; set; }
}
