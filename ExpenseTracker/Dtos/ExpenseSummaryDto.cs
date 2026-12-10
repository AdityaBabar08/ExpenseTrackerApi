namespace ExpenseTracker.Dtos;

public class ExpenseSummaryDto
{
    public decimal TotalAmount { get; set; }
    public int ExpenseCount { get; set; }
    public string? Category { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
}
