using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Dtos;

public class CategoryUpdateDto
{
    [Required]
    [StringLength(50)]
    public string UpdatedCategory { get; set; } = string.Empty;
}
