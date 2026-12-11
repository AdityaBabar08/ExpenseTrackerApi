using ExpenseTracker.Data;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class MigrationTests(ApiFactory factory)
{
    private WebApplicationFactory<Program> WithConnectionString(string connectionString) =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString));

    // A database that does not exist yet, on the same server as the other tests.
    private string NewDatabaseConnectionString() =>
        new NpgsqlConnectionStringBuilder(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection"))
        {
            Database = $"migration_{Guid.NewGuid():N}"
        }.ConnectionString;

    [Fact]
    public async Task Migrate_NewDatabase_AppliesEverythingAndCanRunAgain()
    {
        using var newFactory = WithConnectionString(NewDatabaseConnectionString());

        Assert.Equal(0, await DatabaseMigrator.MigrateAsync(newFactory.Services));
        Assert.Equal(0, await DatabaseMigrator.MigrateAsync(newFactory.Services));

        using var scope = newFactory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
        Assert.False(await dbContext.BudgetAlerts.AnyAsync());
    }

    // For example, when two deployments overlap. The starts are spread out, because the problem this guards against
    // happens when one run begins while another is halfway.
    [Fact]
    public async Task Migrate_OverlappingRuns_AllSucceed()
    {
        for (var round = 0; round < 3; round++)
        {
            using var newFactory = WithConnectionString(NewDatabaseConnectionString());
            using (var scope = newFactory.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IRelationalDatabaseCreator>().CreateAsync();

            var exitCodes = await Task.WhenAll(Enumerable.Range(0, 10).Select(async i =>
            {
                await Task.Delay(i * 15);
                return await DatabaseMigrator.MigrateAsync(newFactory.Services);
            }));

            Assert.All(exitCodes, exitCode => Assert.Equal(0, exitCode));
        }
    }

    [Fact]
    public async Task Migrate_DatabaseUnavailable_ReturnsErrorExitCode()
    {
        using var brokenFactory = WithConnectionString("Host=localhost;Port=1;Database=x;Username=x;Password=x");

        Assert.Equal(1, await DatabaseMigrator.MigrateAsync(brokenFactory.Services));
    }

    // Catches a change to the models that was committed without its migration.
    [Fact]
    public void Models_HaveNoChangesWithoutAMigration()
    {
        using var scope = factory.Services.CreateScope();

        Assert.False(scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.HasPendingModelChanges());
    }
}
