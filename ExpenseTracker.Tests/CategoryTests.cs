using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseTracker.Dtos;
using ExpenseTracker.Tests.Infrastructure;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class CategoryTests(ApiFactory factory)
{
    private async Task<string[]> GetCategoryNamesAsync(HttpClient client, string query = "")
    {
        var categories = await client.GetFromJsonAsync<PagedResponseDto<JsonElement>>($"/categories{query}");
        return categories!.Items.Select(c => c.GetProperty("name").GetString()!).ToArray();
    }

    [Fact]
    public async Task Create_ValidName_SavesCategory()
    {
        var client = await factory.CreateLoggedInClientAsync();

        await client.CreateCategoryAsync("Food");

        Assert.Equal(["Food"], await GetCategoryNamesAsync(client));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankName_ReturnsValidationError(string name)
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.PostAsJsonAsync("/categories", new { categoryName = name });

        await response.AssertValidationErrorAsync("CategoryName");
    }

    [Fact]
    public async Task Create_NameTooLong_ReturnsValidationError()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.PostAsJsonAsync("/categories", new { categoryName = new string('x', 51) });

        await response.AssertValidationErrorAsync("CategoryName");
    }

    [Fact]
    public async Task Create_DuplicateNameInDifferentCase_ReturnsConflict()
    {
        var client = await factory.CreateLoggedInClientAsync();
        await client.CreateCategoryAsync("Food");

        var response = await client.PostAsJsonAsync("/categories", new { categoryName = "FOOD" });

        await response.AssertProblemAsync(HttpStatusCode.Conflict);
    }

    // Simultaneous requests can all pass the "already exists" check, so this relies on the unique index.
    [Fact]
    public async Task Create_SameNameAtTheSameTime_OnlySavesOne()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => client.PostAsJsonAsync("/categories", new { categoryName = "Food" })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(["Food"], await GetCategoryNamesAsync(client));
    }

    [Fact]
    public async Task Create_SameNameAsAnotherUser_IsAllowed()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        await alice.CreateCategoryAsync("Food");

        await bob.CreateCategoryAsync("Food");

        Assert.Equal(["Food"], await GetCategoryNamesAsync(bob));
    }

    [Fact]
    public async Task List_OnlyReturnsOwnCategories()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        await alice.CreateCategoryAsync("Alice category");

        Assert.Empty(await GetCategoryNamesAsync(bob));
    }

    [Fact]
    public async Task List_Pages_ReturnCategoriesInNameOrder()
    {
        var client = await factory.CreateLoggedInClientAsync();
        foreach (var name in new[] { "Rent", "Food", "Travel" })
            await client.CreateCategoryAsync(name);

        Assert.Equal(["Food", "Rent"], await GetCategoryNamesAsync(client, "?page=1&pageSize=2"));
        Assert.Equal(["Travel"], await GetCategoryNamesAsync(client, "?page=2&pageSize=2"));
    }

    [Fact]
    public async Task List_InvalidPagination_ReturnsValidationErrors()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.GetAsync("/categories?page=0&pageSize=101");

        await response.AssertValidationErrorAsync("Page", "PageSize");
    }

    [Fact]
    public async Task Rename_NewName_UpdatesCategory()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var id = await client.CreateCategoryAsync("Food");

        var response = await client.PatchAsJsonAsync($"/categories/{id}", new { updatedCategory = "Groceries" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Groceries"], await GetCategoryNamesAsync(client));
    }

    [Fact]
    public async Task Rename_BlankName_ReturnsValidationErrorAndKeepsName()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var id = await client.CreateCategoryAsync("Food");

        var response = await client.PatchAsJsonAsync($"/categories/{id}", new { updatedCategory = "" });

        await response.AssertValidationErrorAsync("UpdatedCategory");
        Assert.Equal(["Food"], await GetCategoryNamesAsync(client));
    }

    [Fact]
    public async Task Rename_ToNameAlreadyInUse_ReturnsConflict()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var id = await client.CreateCategoryAsync("Food");
        await client.CreateCategoryAsync("Rent");

        var response = await client.PatchAsJsonAsync($"/categories/{id}", new { updatedCategory = "rent" });

        await response.AssertProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Rename_SameNameInDifferentCase_IsAllowed()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var id = await client.CreateCategoryAsync("Food");

        var response = await client.PatchAsJsonAsync($"/categories/{id}", new { updatedCategory = "FOOD" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["FOOD"], await GetCategoryNamesAsync(client));
    }

    [Fact]
    public async Task Rename_AnotherUsersCategory_ReturnsNotFoundAndKeepsName()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var id = await alice.CreateCategoryAsync("Food");

        var response = await bob.PatchAsJsonAsync($"/categories/{id}", new { updatedCategory = "Hacked" });

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
        Assert.Equal(["Food"], await GetCategoryNamesAsync(alice));
    }

    [Fact]
    public async Task Delete_OwnCategory_RemovesCategoryAndItsExpenses()
    {
        var client = await factory.CreateLoggedInClientAsync();
        var id = await client.CreateCategoryAsync("Food");
        var expense = await client.CreateExpenseAsync(id);

        var response = await client.DeleteAsync($"/categories/{id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await GetCategoryNamesAsync(client));
        var expenseResponse = await client.GetAsync($"/expenses/{expense.ExpenseId}");
        Assert.Equal(HttpStatusCode.NotFound, expenseResponse.StatusCode);
    }

    [Fact]
    public async Task Delete_AnotherUsersCategory_ReturnsNotFoundAndKeepsCategory()
    {
        var alice = await factory.CreateLoggedInClientAsync();
        var bob = await factory.CreateLoggedInClientAsync();
        var id = await alice.CreateCategoryAsync("Food");

        var response = await bob.DeleteAsync($"/categories/{id}");

        await response.AssertProblemAsync(HttpStatusCode.NotFound);
        Assert.Equal(["Food"], await GetCategoryNamesAsync(alice));
    }

    [Fact]
    public async Task Delete_NonNumericId_ReturnsBadRequest()
    {
        var client = await factory.CreateLoggedInClientAsync();

        var response = await client.DeleteAsync("/categories/abc");

        await response.AssertProblemAsync(HttpStatusCode.BadRequest);
    }
}
