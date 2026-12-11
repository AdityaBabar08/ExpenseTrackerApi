using System.Collections.Concurrent;
using System.Net.Http.Json;
using ExpenseTracker.Dtos;
using ExpenseTracker.Services;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseTracker.Tests;

// Most tests call the email service directly, with a clock they control, instead of waiting for the background worker.
// The database is shared, so it can contain alerts from other tests. Every check only looks at this test's own user.
[Collection(ApiCollection.Name)]
public class BudgetAlertEmailTests : IDisposable
{
    private record Email(string To, string Subject, string Body);

    private class FakeEmailSender : IEmailSender
    {
        public ConcurrentQueue<Email> Attempts { get; } = new();
        public Func<Email, CancellationToken, Task> OnSend { get; set; } = (_, _) => Task.CompletedTask;

        public Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken)
        {
            var email = new Email(to, subject, body);
            Attempts.Enqueue(email);
            return OnSend(email, cancellationToken);
        }
    }

    private readonly ApiFactory _factory;
    private readonly WebApplicationFactory<Program> _marchFactory;
    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 3, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeEmailSender _sender = new();
    private readonly TestUser _user = TestHelpers.NewUser();

    public BudgetAlertEmailTests(ApiFactory factory)
    {
        _factory = factory;
        _marchFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<IEmailSender>(_sender);
        }));
    }

    public void Dispose() => _marchFactory.Dispose();

    private Email[] OwnAttempts => _sender.Attempts.Where(e => e.To == _user.Email).ToArray();

    private async Task<HttpClient> CreateClientWithAlertsAsync(params string[] categoryNames)
    {
        var client = _marchFactory.CreateClientFor(await _factory.CreateLoggedInClientAsync(_user));
        foreach (var name in categoryNames)
        {
            var categoryId = await client.CreateCategoryAsync(name);
            (await client.PostAsJsonAsync("/budgets", new { categoryId, monthlyLimit = 1000 })).EnsureSuccessStatusCode();
            await client.CreateExpenseAsync(categoryId, amount: 1234.5m, expenseDate: "2026-03-10T12:00:00Z");
        }
        return client;
    }

    private static async Task<BudgetAlertResponseDto> GetAlertAsync(HttpClient client) =>
        Assert.Single((await client.GetFromJsonAsync<PagedResponseDto<BudgetAlertResponseDto>>("/budgets/alerts"))!.Items);

    private async Task SendAllDueAsync(CancellationToken cancellationToken = default)
    {
        bool sent;
        do
        {
            await using var scope = _marchFactory.Services.CreateAsyncScope();
            sent = await scope.ServiceProvider.GetRequiredService<BudgetAlertEmailService>().SendNextAsync(cancellationToken);
        }
        while (sent);
    }

    private void FailForOwnUser() => _sender.OnSend = (email, _) =>
        email.To == _user.Email ? throw new IOException("The mail server is down.") : Task.CompletedTask;

    [Fact]
    public async Task Alert_IsEmailedOnceToItsOwner()
    {
        var client = await CreateClientWithAlertsAsync("Food");
        Assert.Null((await GetAlertAsync(client)).EmailSentAt);

        await SendAllDueAsync();
        _clock.Advance(TimeSpan.FromDays(1));
        await SendAllDueAsync();

        var email = Assert.Single(OwnAttempts);
        Assert.Equal("You have used 100% of your Food budget", email.Subject);
        Assert.Equal("You have spent 1,234.50 of your 1,000.00 Food budget for March 2026.", email.Body);
        Assert.Equal(new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc), (await GetAlertAsync(client)).EmailSentAt);
    }

    [Fact]
    public async Task MailServerDown_RetriesWithLongerDelaysUntilSent()
    {
        var client = await CreateClientWithAlertsAsync("Food");
        FailForOwnUser();

        await SendAllDueAsync();
        Assert.Single(OwnAttempts);

        // The first retry is after 1 minute and the second is 2 minutes later.
        _clock.Advance(TimeSpan.FromSeconds(59));
        await SendAllDueAsync();
        Assert.Single(OwnAttempts);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await SendAllDueAsync();
        Assert.Equal(2, OwnAttempts.Length);

        _clock.Advance(TimeSpan.FromSeconds(119));
        await SendAllDueAsync();
        Assert.Equal(2, OwnAttempts.Length);
        Assert.Null((await GetAlertAsync(client)).EmailSentAt);

        _sender.OnSend = (_, _) => Task.CompletedTask;
        _clock.Advance(TimeSpan.FromSeconds(1));
        await SendAllDueAsync();
        Assert.Equal(3, OwnAttempts.Length);
        Assert.NotNull((await GetAlertAsync(client)).EmailSentAt);
    }

    [Fact]
    public async Task MailServerStaysDown_GivesUpAfterTheLastAttempt()
    {
        var client = await CreateClientWithAlertsAsync("Food");
        FailForOwnUser();

        for (var i = 0; i < BudgetAlertEmailService.MaxAttempts + 5; i++)
        {
            await SendAllDueAsync();
            _clock.Advance(TimeSpan.FromHours(1));
        }

        Assert.Equal(BudgetAlertEmailService.MaxAttempts, OwnAttempts.Length);
        Assert.Null((await GetAlertAsync(client)).EmailSentAt);
    }

    [Fact]
    public async Task OneAlertFails_OthersAreStillSent()
    {
        await CreateClientWithAlertsAsync("Broken", "Food", "Rent");
        _sender.OnSend = (email, _) => email.Subject.Contains("Broken") ? throw new IOException("Rejected.") : Task.CompletedTask;

        await SendAllDueAsync();

        Assert.Equal(3, OwnAttempts.Length);
    }

    [Fact]
    public async Task AppStopsWhileSending_IsSentLater()
    {
        var client = await CreateClientWithAlertsAsync("Food");
        using var shutdown = new CancellationTokenSource();
        _sender.OnSend = (email, cancellationToken) =>
        {
            if (email.To == _user.Email)
                shutdown.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendAllDueAsync(shutdown.Token));

        _sender.OnSend = (_, _) => Task.CompletedTask;
        _clock.Advance(TimeSpan.FromMinutes(1));
        await SendAllDueAsync();

        Assert.Equal(2, OwnAttempts.Length);
        Assert.NotNull((await GetAlertAsync(client)).EmailSentAt);
    }

    // Like running several copies of the app against one database.
    [Fact]
    public async Task SeveralWorkers_SendEachAlertOnce()
    {
        var names = Enumerable.Range(1, 10).Select(i => $"Category {i:00}").ToArray();
        await CreateClientWithAlertsAsync(names);
        _sender.OnSend = (_, cancellationToken) => Task.Delay(20, cancellationToken);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SendAllDueAsync()));

        Assert.Equal(names.Select(name => $"You have used 100% of your {name} budget"), OwnAttempts.Select(e => e.Subject).Order());
    }

    [Fact]
    public async Task BudgetDeletedBeforeSending_SendsNothing()
    {
        var client = await CreateClientWithAlertsAsync("Food");
        await client.DeleteAsync($"/budgets/{(await GetAlertAsync(client)).BudgetId}");

        await SendAllDueAsync();

        Assert.Empty(OwnAttempts);
    }

    [Fact]
    public async Task BackgroundWorker_SendsAlertsWhenEmailIsConfigured()
    {
        await CreateClientWithAlertsAsync("Food");
        var sent = new TaskCompletionSource();
        _sender.OnSend = (email, _) =>
        {
            if (email.To == _user.Email)
                sent.TrySetResult();
            return Task.CompletedTask;
        };

        using var workerFactory = _marchFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Email:SmtpHost", "unused.test");
            builder.UseSetting("Email:From", "alerts@unused.test");
        });
        workerFactory.CreateClient();

        await sent.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
