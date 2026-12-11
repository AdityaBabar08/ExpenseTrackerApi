using System.Net;
using System.Text.Json;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class OpenApiTests(ApiFactory factory)
{
    [Theory]
    [InlineData("/expenses")]
    [InlineData("/categories")]
    [InlineData("/budgets")]
    [InlineData("/budgets/alerts")]
    public async Task Document_ListEndpoint_DescribesOptionalPagination(string path)
    {
        // The document is only served in Development.
        using var developmentFactory = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        var client = developmentFactory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var parameters = document.RootElement.GetProperty("paths").EnumerateObject()
            .Single(p => p.Name.TrimEnd('/') == path).Value
            .GetProperty("get").GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!);

        foreach (var name in new[] { "Page", "PageSize" })
            Assert.False(parameters[name].TryGetProperty("required", out var required) && required.GetBoolean());
        Assert.Equal(100, parameters["PageSize"].GetProperty("schema").GetProperty("maximum").GetInt32());
    }
}
