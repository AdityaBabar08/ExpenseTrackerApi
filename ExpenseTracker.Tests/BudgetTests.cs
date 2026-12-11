using System.Net;
using System.Net.Http.Json;
using ExpenseTracker.Dtos;
using ExpenseTracker.Tests.Infrastructure;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class BudgetTests(ApiFactory factory)
{
    // Separate from BudgetResponseDto, so the calculated values are read from the JSON and not recalculated here.
    private record BudgetStatus(int BudgetId, int CategoryId, string CategoryName, string Month, decimal MonthlyLimit, decimal Spent, decimal Remaining, decimal PercentUsed, BudgetForecastDto? Forecast);

    private static async Task<BudgetStatus> CreateBudgetAsync(HttpClient client, int categoryId, decimal monthlyLimit = 100m)
    {
        var response = await client.PostAsJsonAsync("/budgets", new { categoryId, monthlyLimit });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var budget = (await response.Content.ReadFromJsonAsync<BudgetStatus>())!;
        Assert.Equal($"/budgets/{budget.BudgetId}", response.Headers.Location?.ToString());
        return budget;
    }

    private static async Task<BudgetStatus> GetBudgetAsync(HttpClient client, int id, string month) =>
        (await client.GetFromJsonAsync<BudgetStatus>($"/budgets/{id}?month={month}"))!;

    [Fact]
    public async Task Create_CategoryWithExpensesThisMonth_IncludesThem()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync("Food");
        await client.CreateExpenseAsync(categoryId, amount: 25m, expenseDate: DateTime.UtcNow.ToString("O"));

        var budget = await CreateBudgetAsync(client, categoryId, monthlyLimit: 200m);

        Assert.Equal(categoryId, budget.CategoryId);
        Assert.Equal("Food", budget.CategoryName);
        Assert.Equal(200m, budget.MonthlyLimit);
        Assert.Equal(25m, budget.Spent);
    }

    [Fact]
    public async Task Create_InvalidFields_ReturnsAllValidationErrors()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.PostAsJsonAsync("/budgets", new { categoryId = 0, monthlyLimit = 0 });

        await response.AssertValidationErrorAsync("CategoryId", "MonthlyLimit");
    }

    [Fact]
    public async Task Create_AnotherUsersCategory_ReturnsBadRequest()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var aliceCategoryId = await alice.CreateCategoryAsync();

        var response = await bob.PostAsJsonAsync("/budgets", new { categoryId = aliceCategoryId, monthlyLimit = 100 });

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_CategoryAlreadyHasBudget_ReturnsConflict()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        await CreateBudgetAsync(client, categoryId);

        var response = await client.PostAsJsonAsync("/budgets", new { categoryId, monthlyLimit = 50 });

        await response.AssertProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Create_SameCategoryAtTheSameTime_OnlySavesOne()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => client.PostAsJsonAsync("/budgets", new { categoryId, monthlyLimit = 100 })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Get_NoExpenses_ReturnsZeroSpent()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await CreateBudgetAsync(client, await client.CreateCategoryAsync(), monthlyLimit: 100m);

        var budget = await GetBudgetAsync(client, created.BudgetId, "2026-03");

        Assert.Equal("2026-03", budget.Month);
        Assert.Equal(0m, budget.Spent);
        Assert.Equal(100m, budget.Remaining);
        Assert.Equal(0m, budget.PercentUsed);
    }

    [Fact]
    public async Task Get_OnlyCountsExpensesInTheMonthAndCategory()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var foodId = await client.CreateCategoryAsync("Food");
        var rentId = await client.CreateCategoryAsync("Rent");
        var created = await CreateBudgetAsync(client, foodId, monthlyLimit: 300m);
        await client.CreateExpenseAsync(foodId, amount: 1000m, expenseDate: "2026-02-28T23:59:59Z");
        await client.CreateExpenseAsync(foodId, amount: 40m, expenseDate: "2026-03-01T00:00:00Z");
        await client.CreateExpenseAsync(foodId, amount: 60m, expenseDate: "2026-03-31T23:59:59Z");
        await client.CreateExpenseAsync(foodId, amount: 1000m, expenseDate: "2026-04-01T00:00:00Z");
        await client.CreateExpenseAsync(rentId, amount: 1000m, expenseDate: "2026-03-15T00:00:00Z");

        var budget = await GetBudgetAsync(client, created.BudgetId, "2026-03");

        Assert.Equal(100m, budget.Spent);
        Assert.Equal(200m, budget.Remaining);
        Assert.Equal(33.33m, budget.PercentUsed);
    }

    [Fact]
    public async Task Get_OverBudget_ReturnsNegativeRemaining()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var created = await CreateBudgetAsync(client, categoryId, monthlyLimit: 100m);
        await client.CreateExpenseAsync(categoryId, amount: 150m, expenseDate: "2026-03-15T00:00:00Z");

        var budget = await GetBudgetAsync(client, created.BudgetId, "2026-03");

        Assert.Equal(-50m, budget.Remaining);
        Assert.Equal(150m, budget.PercentUsed);
    }

    [Fact]
    public async Task Get_ExpenseEditedAndDeleted_UpdatesSpent()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var created = await CreateBudgetAsync(client, categoryId);
        var expense = await client.CreateExpenseAsync(categoryId, amount: 10m, expenseDate: "2026-03-15T00:00:00Z");

        await client.PatchAsJsonAsync($"/expenses/{expense.ExpenseId}", new { amount = 30 });
        Assert.Equal(30m, (await GetBudgetAsync(client, created.BudgetId, "2026-03")).Spent);

        await client.DeleteAsync($"/expenses/{expense.ExpenseId}");
        Assert.Equal(0m, (await GetBudgetAsync(client, created.BudgetId, "2026-03")).Spent);
    }

    [Fact]
    public async Task Get_NoMonth_UsesCurrentUtcMonth()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var created = await CreateBudgetAsync(client, categoryId);
        await client.CreateExpenseAsync(categoryId, amount: 10m, expenseDate: "2026-03-31T12:00:00Z");
        await client.CreateExpenseAsync(categoryId, amount: 20m, expenseDate: "2026-04-01T12:00:00Z");

        // Already April in India, but still March in UTC.
        using var marchFactory = factory.WithFixedTime(new DateTimeOffset(2026, 4, 1, 2, 0, 0, TimeSpan.FromHours(5.5)));
        var marchClient = marchFactory.CreateClientFor(client);

        var budget = await marchClient.GetFromJsonAsync<BudgetStatus>($"/budgets/{created.BudgetId}");

        Assert.Equal("2026-03", budget!.Month);
        Assert.Equal(10m, budget.Spent);
    }

    [Fact]
    public async Task Get_CurrentMonth_ForecastsFromExpensesUpToToday()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var created = await CreateBudgetAsync(client, categoryId, monthlyLimit: 300m);
        await client.CreateExpenseAsync(categoryId, amount: 1000m, expenseDate: "2026-02-28T12:00:00Z");
        await client.CreateExpenseAsync(categoryId, amount: 60m, expenseDate: "2026-03-01T00:00:00Z");
        await client.CreateExpenseAsync(categoryId, amount: 40m, expenseDate: "2026-03-10T23:59:59Z");
        await client.CreateExpenseAsync(categoryId, amount: 50m, expenseDate: "2026-03-11T00:00:00Z");
        using var marchFactory = factory.WithFixedTime(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
        var marchClient = marchFactory.CreateClientFor(client);

        var budget = await marchClient.GetFromJsonAsync<BudgetStatus>($"/budgets/{created.BudgetId}");
        var listed = Assert.Single((await marchClient.GetFromJsonAsync<PagedResponseDto<BudgetStatus>>("/budgets"))!.Items);

        // 100 in 10 days is 10 a day. With 150 already counted, the remaining 150 lasts 15 days.
        Assert.Equal(150m, budget!.Spent);
        Assert.Equal(10m, budget.Forecast!.DailyAverage);
        Assert.Equal(360m, budget.Forecast.ProjectedSpent);
        Assert.Equal(new DateOnly(2026, 3, 26), budget.Forecast.ExceedsOn);
        Assert.Equivalent(budget, listed, strict: true);
    }

    [Theory]
    [InlineData("2026-02")]
    [InlineData("2026-04")]
    public async Task Get_AnotherMonth_HasNoForecast(string month)
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await CreateBudgetAsync(client, await client.CreateCategoryAsync());
        using var marchFactory = factory.WithFixedTime(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));

        var budget = await GetBudgetAsync(marchFactory.CreateClientFor(client), created.BudgetId, month);

        Assert.Null(budget.Forecast);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-03-15")]
    [InlineData("march")]
    [InlineData("")]
    [InlineData("9999-12")]
    public async Task Get_InvalidMonth_ReturnsValidationError(string month)
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await CreateBudgetAsync(client, await client.CreateCategoryAsync());

        await (await client.GetAsync($"/budgets?month={month}")).AssertValidationErrorAsync("Month");
        await (await client.GetAsync($"/budgets/{created.BudgetId}?month={month}")).AssertValidationErrorAsync("Month");
    }

    [Theory]
    [InlineData("0001-01")]
    [InlineData("9999-11")]
    public async Task Get_EarliestAndLatestMonth_AreAllowed(string month)
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await CreateBudgetAsync(client, await client.CreateCategoryAsync());

        Assert.Equal(month, (await GetBudgetAsync(client, created.BudgetId, month)).Month);
    }

    [Fact]
    public async Task List_Pages_ReturnOwnBudgetsInCategoryOrder()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        await CreateBudgetAsync(bob, await bob.CreateCategoryAsync("Bob category"));
        foreach (var name in new[] { "Rent", "Food", "Travel" })
        {
            var categoryId = await alice.CreateCategoryAsync(name);
            await CreateBudgetAsync(alice, categoryId);
            await alice.CreateExpenseAsync(categoryId, amount: name.Length, expenseDate: "2026-03-15T00:00:00Z");
        }

        var first = await alice.GetFromJsonAsync<PagedResponseDto<BudgetStatus>>("/budgets?month=2026-03&pageSize=2");
        var second = await alice.GetFromJsonAsync<PagedResponseDto<BudgetStatus>>("/budgets?month=2026-03&pageSize=2&page=2");

        Assert.Equal([("Food", 4m), ("Rent", 4m)], first!.Items.Select(b => (b.CategoryName, b.Spent)));
        Assert.Equal([("Travel", 6m)], second!.Items.Select(b => (b.CategoryName, b.Spent)));
        Assert.Equal(3, first.TotalCount);
    }

    [Fact]
    public async Task Patch_NewLimit_UpdatesBudget()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await CreateBudgetAsync(client, await client.CreateCategoryAsync(), monthlyLimit: 100m);

        var response = await client.PatchAsJsonAsync($"/budgets/{created.BudgetId}", new { monthlyLimit = 250 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(250m, (await response.Content.ReadFromJsonAsync<BudgetStatus>())!.MonthlyLimit);
        Assert.Equal(250m, (await GetBudgetAsync(client, created.BudgetId, "2026-03")).MonthlyLimit);
    }

    [Fact]
    public async Task Patch_MissingLimit_ReturnsValidationError()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await CreateBudgetAsync(client, await client.CreateCategoryAsync());

        var response = await client.PatchAsJsonAsync($"/budgets/{created.BudgetId}", new { });

        await response.AssertValidationErrorAsync("MonthlyLimit");
    }

    [Fact]
    public async Task AnotherUsersBudget_ReturnsNotFoundAndKeepsBudget()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var created = await CreateBudgetAsync(alice, await alice.CreateCategoryAsync(), monthlyLimit: 100m);
        var path = $"/budgets/{created.BudgetId}";

        await (await bob.GetAsync(path)).AssertProblemAsync(HttpStatusCode.NotFound);
        await (await bob.PatchAsJsonAsync(path, new { monthlyLimit = 1 })).AssertProblemAsync(HttpStatusCode.NotFound);
        await (await bob.DeleteAsync(path)).AssertProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal(100m, (await GetBudgetAsync(alice, created.BudgetId, "2026-03")).MonthlyLimit);
    }

    [Fact]
    public async Task Delete_OwnBudget_KeepsCategoryAndExpenses()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var expense = await client.CreateExpenseAsync(categoryId);
        var created = await CreateBudgetAsync(client, categoryId);

        var response = await client.DeleteAsync($"/budgets/{created.BudgetId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/budgets/{created.BudgetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/expenses/{expense.ExpenseId}")).StatusCode);
    }

    [Fact]
    public async Task DeleteCategory_WithBudget_RemovesBudget()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var created = await CreateBudgetAsync(client, categoryId);

        var response = await client.DeleteAsync($"/categories/{categoryId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/budgets/{created.BudgetId}")).StatusCode);
    }
}
