using System.Text.Json.Serialization;

namespace ExpenseTracker.Dtos;

// A budget together with how much of it was spent in one month.
public class BudgetResponseDto
{
    public int BudgetId { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string Month { get; set; } = string.Empty;
    public decimal MonthlyLimit { get; set; }
    public decimal Spent { get; set; }

    // Negative when the budget is exceeded.
    public decimal Remaining => MonthlyLimit - Spent;
    public decimal PercentUsed => Math.Round(Spent / MonthlyLimit * 100, 2);

    // Only for the current month, and not on its first days.
    public BudgetForecastDto? Forecast { get; set; }

    // Leaves out expenses dated after today. Only used to calculate the forecast.
    [JsonIgnore]
    public decimal SpentToDate { get; set; }
}
