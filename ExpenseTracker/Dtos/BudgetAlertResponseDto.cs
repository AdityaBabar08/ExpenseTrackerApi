namespace ExpenseTracker.Dtos;

public class BudgetAlertResponseDto
{
    public int BudgetAlertId { get; set; }
    public int BudgetId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string Month { get; set; } = string.Empty;
    public int Threshold { get; set; }
    public decimal MonthlyLimit { get; set; }
    public decimal Spent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? EmailSentAt { get; set; }
}
