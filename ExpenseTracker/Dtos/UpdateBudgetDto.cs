using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

public class UpdateBudgetDto
{
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal MonthlyLimit { get; set; }
}
