using System.Globalization;
using System.Security.Claims;
using ExpenseTracker.Data;
using ExpenseTracker.Dtos;
using ExpenseTracker.Extensions;
using ExpenseTracker.Models;
using ExpenseTracker.Services;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Endpoints;

public static class BudgetEndpoints
{
    private static readonly Dictionary<string, string[]> MonthErrors = new()
    {
        ["Month"] = ["The Month field must be a year and month, for example 2026-03."]
    };

    public static void MapBudgetEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/budgets").RequireAuthorization();

        group.MapGet("/", async (string? month, [AsParameters] PaginationQuery pagination, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            var today = BudgetMonth.Today(timeProvider);
            if (ParseMonthOrNull(month, today) is not { } monthStart)
                return Results.ValidationProblem(MonthErrors);

            var budgets = OwnBudgets(dbContext, user)
                .OrderBy(b => b.Category.Name)
                .ThenBy(b => b.BudgetId);

            var page = await WithSpending(budgets, monthStart, today).ToPagedResponseAsync(pagination, cancellationToken);
            foreach (var budget in page.Items)
                AddForecast(budget, monthStart, today);

            return Results.Ok(page);
        });

        group.MapGet("/{id:int}", async (int id, string? month, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            var today = BudgetMonth.Today(timeProvider);
            if (ParseMonthOrNull(month, today) is not { } monthStart)
                return Results.ValidationProblem(MonthErrors);

            var budget = await GetStatusOrNullAsync(OwnBudgets(dbContext, user).Where(b => b.BudgetId == id), monthStart, today, cancellationToken);

            return budget is null ? Results.NotFound() : Results.Ok(budget);
        });

        group.MapGet("/alerts", async ([AsParameters] PaginationQuery pagination, ClaimsPrincipal user, AppDbContext dbContext, CancellationToken cancellationToken) =>
        {
            int userId = GetUserId(user);
            return await dbContext.BudgetAlerts
                .Where(a => a.Budget.Category.UserId == userId)
                .OrderByDescending(a => a.CreatedAt)
                .ThenByDescending(a => a.BudgetAlertId)
                .Select(a => new BudgetAlertResponseDto
                {
                    BudgetAlertId = a.BudgetAlertId,
                    BudgetId = a.BudgetId,
                    CategoryName = a.Budget.Category.Name,
                    Month = a.Month.ToString(BudgetMonth.Format, CultureInfo.InvariantCulture),
                    Threshold = a.Threshold,
                    MonthlyLimit = a.MonthlyLimit,
                    Spent = a.Spent,
                    CreatedAt = a.CreatedAt,
                    EmailSentAt = a.EmailSentAt
                })
                .ToPagedResponseAsync(pagination, cancellationToken);
        });

        group.MapPost("/", async (CreateBudgetDto budgetDto, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider) =>
        {
            int userId = GetUserId(user);
            bool categoryExists = await dbContext.Categories.AnyAsync(c => c.CategoryId == budgetDto.CategoryId && c.UserId == userId);
            if (!categoryExists)
                return Results.Problem(detail: $"Category '{budgetDto.CategoryId}' does not exist.", statusCode: StatusCodes.Status400BadRequest);

            // The unique index on CategoryId covers simultaneous requests that both pass this check.
            bool budgetExists = await dbContext.Budgets.AnyAsync(b => b.CategoryId == budgetDto.CategoryId);
            if (budgetExists)
                return Results.Problem(detail: "This category already has a budget.", statusCode: StatusCodes.Status409Conflict);

            var budget = new Budget { CategoryId = budgetDto.CategoryId, MonthlyLimit = budgetDto.MonthlyLimit };
            dbContext.Budgets.Add(budget);
            await dbContext.SaveChangesAsync();

            // The category may already have expenses this month, so the response includes them.
            var today = BudgetMonth.Today(timeProvider);
            var response = await GetStatusOrNullAsync(dbContext.Budgets.Where(b => b.BudgetId == budget.BudgetId), BudgetMonth.StartOf(today), today);
            return Results.Created($"/budgets/{budget.BudgetId}", response);
        });

        group.MapPatch("/{id:int}", async (int id, UpdateBudgetDto updateDto, ClaimsPrincipal user, AppDbContext dbContext, TimeProvider timeProvider) =>
        {
            var budget = await OwnBudgets(dbContext, user).FirstOrDefaultAsync(b => b.BudgetId == id);
            if (budget is null)
                return Results.NotFound();

            budget.MonthlyLimit = updateDto.MonthlyLimit;
            await dbContext.SaveChangesAsync();

            var today = BudgetMonth.Today(timeProvider);
            return Results.Ok(await GetStatusOrNullAsync(dbContext.Budgets.Where(b => b.BudgetId == id), BudgetMonth.StartOf(today), today));
        });

        group.MapDelete("/{id:int}", async (int id, ClaimsPrincipal user, AppDbContext dbContext) =>
        {
            var budget = await OwnBudgets(dbContext, user).FirstOrDefaultAsync(b => b.BudgetId == id);
            if (budget is null)
                return Results.NotFound();

            dbContext.Budgets.Remove(budget);
            await dbContext.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static int GetUserId(ClaimsPrincipal user) => int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static IQueryable<Budget> OwnBudgets(AppDbContext dbContext, ClaimsPrincipal user)
    {
        int userId = GetUserId(user);
        return dbContext.Budgets.Where(b => b.Category.UserId == userId);
    }

    // No month means the current one. Returns null when the value is not a valid month.
    private static DateOnly? ParseMonthOrNull(string? month, DateOnly today)
    {
        if (month is null)
            return BudgetMonth.StartOf(today);

        // The last supported month has no following month to use as the end of the range.
        return DateOnly.TryParseExact(month, BudgetMonth.Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart)
            && monthStart < new DateOnly(9999, 12, 1)
                ? monthStart
                : null;
    }

    // Spending is calculated from the expenses each time, so edited, deleted and backdated expenses are always counted correctly.
    private static IQueryable<BudgetResponseDto> WithSpending(IQueryable<Budget> budgets, DateOnly monthStart, DateOnly today)
    {
        var (from, before) = BudgetMonth.ToUtcRange(monthStart);
        var tomorrow = today.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var month = monthStart.ToString(BudgetMonth.Format, CultureInfo.InvariantCulture);

        return budgets.Select(b => new BudgetResponseDto
        {
            BudgetId = b.BudgetId,
            CategoryId = b.CategoryId,
            CategoryName = b.Category.Name,
            Month = month,
            MonthlyLimit = b.MonthlyLimit,
            Spent = b.Category.Expenses
                .Where(e => e.ExpenseDate >= from && e.ExpenseDate < before)
                .Sum(e => e.Amount),
            SpentToDate = b.Category.Expenses
                .Where(e => e.ExpenseDate >= from && e.ExpenseDate < before && e.ExpenseDate < tomorrow)
                .Sum(e => e.Amount)
        });
    }

    private static async Task<BudgetResponseDto?> GetStatusOrNullAsync(IQueryable<Budget> budgets, DateOnly monthStart, DateOnly today, CancellationToken cancellationToken = default)
    {
        var budget = await WithSpending(budgets, monthStart, today).SingleOrDefaultAsync(cancellationToken);
        if (budget is not null)
            AddForecast(budget, monthStart, today);

        return budget;
    }

    // Past months are finished and future months have no pace yet, so only the current month has a forecast.
    private static void AddForecast(BudgetResponseDto budget, DateOnly monthStart, DateOnly today)
    {
        if (monthStart == BudgetMonth.StartOf(today))
            budget.Forecast = BudgetForecast.Calculate(budget.MonthlyLimit, budget.Spent, budget.SpentToDate, today);
    }
}
