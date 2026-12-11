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
}
