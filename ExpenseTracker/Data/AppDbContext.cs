using Microsoft.EntityFrameworkCore;
using ExpenseTracker.Models;

namespace ExpenseTracker.Data;


public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users { get; set; }
    public DbSet<Expense> Expenses { get; set; }
    public DbSet<Category> Categories { get; set; }
    public DbSet<Budget> Budgets { get; set; }
    public DbSet<BudgetAlert> BudgetAlerts { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Expense>()
            .Property(e => e.Amount)
            .HasPrecision(18, 2);   // remember this from our decimal discussion?

        modelBuilder.Entity<Budget>()
            .Property(b => b.MonthlyLimit)
            .HasPrecision(18, 2);

        // One-to-one, so EF also creates a unique index on CategoryId.
        modelBuilder.Entity<Budget>()
            .HasOne(b => b.Category)
            .WithOne()
            .HasForeignKey<Budget>(b => b.CategoryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<BudgetAlert>(alert =>
        {
            alert.Property(a => a.MonthlyLimit).HasPrecision(18, 2);

            // No precision, because a sum of expenses can be larger than any single amount.
            alert.Property(a => a.Spent).HasColumnType("numeric");

            // The database guarantees that each alert is only created once for the same limit.
            alert.HasIndex(a => new { a.BudgetId, a.Month, a.MonthlyLimit, a.Threshold }).IsUnique();

            // Only contains alerts that still have to be emailed, so it stays small however many alerts there are.
            alert.HasIndex(a => a.NextEmailAttemptAt).HasFilter("\"NextEmailAttemptAt\" IS NOT NULL");

            alert.HasOne(a => a.Budget)
                .WithMany()
                .HasForeignKey(a => a.BudgetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<User>()
            .HasIndex(u => u.UserName)
            .IsUnique();

        modelBuilder.Entity<User>()
            .HasIndex(u => u.Email)
            .IsUnique();

        modelBuilder.Entity<Category>()
            .HasIndex(c => new { c.UserId, c.Name })
            .IsUnique();

        // Supports listing a user's expenses by date and filtering them by date range.
        modelBuilder.Entity<Expense>()
            .HasIndex(e => new { e.UserId, e.ExpenseDate });

        modelBuilder.Entity<Category>()
            .HasOne(c => c.User)
            .WithMany(u => u.Categories)
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Expense>()
            .HasOne(e => e.Category)
            .WithMany(c => c.Expenses)
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Expense>()
            .HasOne(e => e.User)
            .WithMany(u => u.Expenses)
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Cascade);


    }
}