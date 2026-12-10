using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

// Every field is optional in a PATCH, and these rules only apply to fields that are sent.
public class UpdateExpenseDto
{
    [StringLength(100)]
    [RegularExpression(@".*\S.*", ErrorMessage = "The Title field cannot be blank.")]
    public string? Title { get; set; }

    [StringLength(500)]
    public string? Description { get; set; }

    [Range(typeof(decimal), "0.01", "9999999999999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal? Amount { get; set; }

    public DateTime? ExpenseDate { get; set; }

    public int? CategoryId { get; set; }
}
