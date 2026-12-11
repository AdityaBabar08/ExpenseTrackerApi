using System.Net;
using System.Net.Http.Json;
using System.Text;
using ExpenseTracker.Dtos;
using ExpenseTracker.DTOs;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class ExpenseTests(ApiFactory factory)
{
    private const string ValidDate = "2026-03-20T10:00:00Z";

    [Fact]
    public async Task Create_ValidExpense_ReturnsExpenseAndLocation()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync("Food");

        var response = await client.PostAsJsonAsync("/expenses", new { title = "Lunch", description = "With team", amount = 12.50m, expenseDate = ValidDate, categoryId });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var expense = await response.Content.ReadFromJsonAsync<ExpenseResponseDto>();
        Assert.Equal("Lunch", expense!.Title);
        Assert.Equal("With team", expense.Description);
        Assert.Equal(12.50m, expense.Amount);
        Assert.Equal("Food", expense.CategoryName);
        Assert.Equal($"/expenses/{expense.ExpenseId}", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Create_NoDescription_IsAllowed()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();

        var expense = await client.CreateExpenseAsync(categoryId);

        Assert.Null(expense.Description);
    }

    [Fact]
    public async Task Create_InvalidFields_ReturnsAllValidationErrors()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.PostAsJsonAsync("/expenses", new { title = "", amount = -5, expenseDate = ValidDate, categoryId = 0 });

        await response.AssertValidationErrorAsync("Title", "Amount", "CategoryId");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10000000000000000")]
    public async Task Create_AmountOutOfRange_ReturnsValidationError(string amount)
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();

        var response = await client.PostAsJsonAsync("/expenses", new { title = "t", amount = decimal.Parse(amount), expenseDate = ValidDate, categoryId });

        await response.AssertValidationErrorAsync("Amount");
    }

    [Fact]
    public async Task Create_LargestAllowedAmount_IsSaved()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();

        var expense = await client.CreateExpenseAsync(categoryId, amount: 9999999999999999.99m);

        Assert.Equal(9999999999999999.99m, expense.Amount);
    }

    [Theory]
    [InlineData("2026-03-20T10:00:00")]
    [InlineData("2026-03-20")]
    public async Task Create_DateWithoutTimezone_ReturnsValidationError(string expenseDate)
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();

        var response = await client.PostAsJsonAsync("/expenses", new { title = "t", amount = 1, expenseDate, categoryId });

        await response.AssertValidationErrorAsync("ExpenseDate");
    }

    [Fact]
    public async Task Create_MissingDate_ReturnsValidationError()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();

        var response = await client.PostAsJsonAsync("/expenses", new { title = "t", amount = 1, categoryId });

        await response.AssertValidationErrorAsync("ExpenseDate");
    }

    [Fact]
    public async Task Create_DateWithOffset_IsStoredAsUtc()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();

        var created = await client.CreateExpenseAsync(categoryId, expenseDate: "2026-03-20T10:00:00+05:30");

        var expense = await client.GetFromJsonAsync<ExpenseResponseDto>($"/expenses/{created.ExpenseId}");
        Assert.Equal(new DateTime(2026, 3, 20, 4, 30, 0, DateTimeKind.Utc), expense!.ExpenseDate);
        Assert.Equal(DateTimeKind.Utc, expense.ExpenseDate.Kind);
    }

    [Fact]
    public async Task Create_UnknownCategory_ReturnsBadRequest()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.PostAsJsonAsync("/expenses", new { title = "t", amount = 1, expenseDate = ValidDate, categoryId = int.MaxValue });

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_AnotherUsersCategory_ReturnsBadRequest()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var aliceCategoryId = await alice.CreateCategoryAsync();

        var response = await bob.PostAsJsonAsync("/expenses", new { title = "t", amount = 1, expenseDate = ValidDate, categoryId = aliceCategoryId });

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("{\"title\":")]
    [InlineData("{\"title\":\"t\",\"amount\":\"not-a-number\"}")]
    public async Task Create_UnreadableJson_ReturnsBadRequest(string json)
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.PostAsync("/expenses", new StringContent(json, Encoding.UTF8, "application/json"));

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task List_OnlyReturnsOwnExpenses()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var aliceExpense = await alice.CreateExpenseAsync(await alice.CreateCategoryAsync());
        await bob.CreateExpenseAsync(await bob.CreateCategoryAsync());

        var expenses = await alice.GetFromJsonAsync<PagedResponseDto<ExpenseResponseDto>>("/expenses");

        Assert.Equal(aliceExpense.ExpenseId, Assert.Single(expenses!.Items).ExpenseId);
    }

    [Fact]
    public async Task List_CategoryFilter_OnlyReturnsThatCategory()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var foodExpense = await client.CreateExpenseAsync(await client.CreateCategoryAsync("Food"));
        await client.CreateExpenseAsync(await client.CreateCategoryAsync("Rent"));

        var expenses = await client.GetFromJsonAsync<PagedResponseDto<ExpenseResponseDto>>("/expenses?category=Food");

        Assert.Equal(foodExpense.ExpenseId, Assert.Single(expenses!.Items).ExpenseId);
        Assert.Equal(1, expenses.TotalCount);
    }

    [Fact]
    public async Task List_NoPaginationParameters_UsesDefaults()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        for (var i = 0; i < 21; i++)
            await client.CreateExpenseAsync(categoryId);

        var expenses = await client.GetFromJsonAsync<PagedResponseDto<ExpenseResponseDto>>("/expenses");

        Assert.Equal(20, expenses!.Items.Count);
        Assert.Equal(1, expenses.Page);
        Assert.Equal(20, expenses.PageSize);
        Assert.Equal(21, expenses.TotalCount);
        Assert.Equal(2, expenses.TotalPages);
    }

    [Fact]
    public async Task List_Pages_ReturnEveryExpenseOnceNewestFirst()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var categoryId = await client.CreateCategoryAsync();
        var middle = await client.CreateExpenseAsync(categoryId, expenseDate: "2026-03-15T12:00:00Z");
        var middleAddedLater = await client.CreateExpenseAsync(categoryId, expenseDate: "2026-03-15T12:00:00Z");
        var newest = await client.CreateExpenseAsync(categoryId, expenseDate: "2026-03-20T12:00:00Z");
        var oldest = await client.CreateExpenseAsync(categoryId, expenseDate: "2026-03-10T12:00:00Z");

        var first = await client.GetFromJsonAsync<PagedResponseDto<ExpenseResponseDto>>("/expenses?page=1&pageSize=2");
        var second = await client.GetFromJsonAsync<PagedResponseDto<ExpenseResponseDto>>("/expenses?page=2&pageSize=2");

        Assert.Equal([newest.ExpenseId, middleAddedLater.ExpenseId], first!.Items.Select(e => e.ExpenseId));
        Assert.Equal([middle.ExpenseId, oldest.ExpenseId], second!.Items.Select(e => e.ExpenseId));
        Assert.Equal(2, second.TotalPages);
    }

    [Theory]
    [InlineData("page=2")]
    [InlineData("page=21474836&pageSize=100")]
    public async Task List_PageAfterTheLast_ReturnsNoItems(string query)
    {
        var client = await factory.CreateLoggedInClientAsync();
        await client.CreateExpenseAsync(await client.CreateCategoryAsync());

        var expenses = await client.GetFromJsonAsync<PagedResponseDto<ExpenseResponseDto>>($"/expenses?{query}");

        Assert.Empty(expenses!.Items);
        Assert.Equal(1, expenses.TotalCount);
    }

    [Theory]
    [InlineData("page=0", "Page")]
    [InlineData("page=2147483647", "Page")]
    [InlineData("pageSize=0", "PageSize")]
    [InlineData("pageSize=101", "PageSize")]
    public async Task List_PaginationOutOfRange_ReturnsValidationError(string query, string field)
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.GetAsync($"/expenses?{query}");

        await response.AssertValidationErrorAsync(field);
    }

    [Fact]
    public async Task List_NonNumericPage_ReturnsBadRequest()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.GetAsync("/expenses?page=abc");

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Get_AnotherUsersExpense_ReturnsNotFound()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var expense = await alice.CreateExpenseAsync(await alice.CreateCategoryAsync());

        var response = await bob.GetAsync($"/expenses/{expense.ExpenseId}");

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Patch_OneField_LeavesOtherFieldsUnchanged()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await client.CreateExpenseAsync(await client.CreateCategoryAsync("Food"), amount: 10m, expenseDate: ValidDate);

        var response = await client.PatchAsJsonAsync($"/expenses/{created.ExpenseId}", new { title = "New title" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var expense = await client.GetFromJsonAsync<ExpenseResponseDto>($"/expenses/{created.ExpenseId}");
        Assert.Equal("New title", expense!.Title);
        Assert.Equal(10m, expense.Amount);
        Assert.Equal(created.ExpenseDate, expense.ExpenseDate);
        Assert.Equal("Food", expense.CategoryName);
    }

    [Fact]
    public async Task Patch_NewCategory_MovesExpense()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await client.CreateExpenseAsync(await client.CreateCategoryAsync("Food"));
        var rentId = await client.CreateCategoryAsync("Rent");

        var response = await client.PatchAsJsonAsync($"/expenses/{created.ExpenseId}", new { categoryId = rentId });

        var expense = await response.Content.ReadFromJsonAsync<ExpenseResponseDto>();
        Assert.Equal("Rent", expense!.CategoryName);
    }

    [Fact]
    public async Task Patch_AnotherUsersCategory_ReturnsBadRequest()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var aliceCategoryId = await alice.CreateCategoryAsync();
        var bobExpense = await bob.CreateExpenseAsync(await bob.CreateCategoryAsync());

        var response = await bob.PatchAsJsonAsync($"/expenses/{bobExpense.ExpenseId}", new { categoryId = aliceCategoryId });

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Patch_BlankTitle_ReturnsValidationError()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await client.CreateExpenseAsync(await client.CreateCategoryAsync());

        var response = await client.PatchAsJsonAsync($"/expenses/{created.ExpenseId}", new { title = "   " });

        await response.AssertValidationErrorAsync("Title");
    }

    [Fact]
    public async Task Patch_NegativeAmount_ReturnsValidationError()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await client.CreateExpenseAsync(await client.CreateCategoryAsync());

        var response = await client.PatchAsJsonAsync($"/expenses/{created.ExpenseId}", new { amount = -1 });

        await response.AssertValidationErrorAsync("Amount");
    }

    [Fact]
    public async Task Patch_DateWithoutTimezone_ReturnsValidationErrorAndKeepsDate()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await client.CreateExpenseAsync(await client.CreateCategoryAsync(), expenseDate: ValidDate);

        var response = await client.PatchAsJsonAsync($"/expenses/{created.ExpenseId}", new { expenseDate = "2026-04-01T10:00:00" });

        await response.AssertValidationErrorAsync("ExpenseDate");
        var expense = await client.GetFromJsonAsync<ExpenseResponseDto>($"/expenses/{created.ExpenseId}");
        Assert.Equal(created.ExpenseDate, expense!.ExpenseDate);
    }

    [Fact]
    public async Task Patch_AnotherUsersExpense_ReturnsNotFoundAndKeepsExpense()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var created = await alice.CreateExpenseAsync(await alice.CreateCategoryAsync());

        var response = await bob.PatchAsJsonAsync($"/expenses/{created.ExpenseId}", new { title = "Hacked" });

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
        var expense = await alice.GetFromJsonAsync<ExpenseResponseDto>($"/expenses/{created.ExpenseId}");
        Assert.Equal(created.Title, expense!.Title);
    }

    [Fact]
    public async Task Delete_OwnExpense_RemovesExpense()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var created = await client.CreateExpenseAsync(await client.CreateCategoryAsync());

        var response = await client.DeleteAsync($"/expenses/{created.ExpenseId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var getResponse = await client.GetAsync($"/expenses/{created.ExpenseId}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
    }

    [Fact]
    public async Task Delete_AnotherUsersExpense_ReturnsNotFoundAndKeepsExpense()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var created = await alice.CreateExpenseAsync(await alice.CreateCategoryAsync());

        var response = await bob.DeleteAsync($"/expenses/{created.ExpenseId}");

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
        var getResponse = await alice.GetAsync($"/expenses/{created.ExpenseId}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
    }

    [Fact]
    public async Task UnexpectedError_DatabaseUnavailable_Returns500WithoutInternalDetails()
    {
        using var brokenFactory = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=localhost;Port=1;Database=x;Username=x;Password=secret-value"));
        var client = brokenFactory.CreateClient();

        var response = await client.LoginAsync("someone", "some-password");

        var problem = await response.AssertProblemAsync(HttpStatusCode.InternalServerError);
        Assert.Equal("An unexpected error occurred.", problem.Detail);
    }
}
