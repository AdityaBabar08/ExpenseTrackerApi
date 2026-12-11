using ExpenseTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Tests;

[Collection(ApiCollection.Name)]
public class StartupTests(ApiFactory factory)
{
    [Theory]
    [InlineData("ConnectionStrings:DefaultConnection", "", "ConnectionStrings:DefaultConnection is missing")]
    [InlineData("ConnectionStrings:DefaultConnection", "postgres://user:secret-value@db.test/app", "ConnectionStrings:DefaultConnection is not valid")]
    [InlineData("ConnectionStrings:DefaultConnection", "Database=app;Password=secret-value", "ConnectionStrings:DefaultConnection is not valid")]
    [InlineData("Jwt:Key", "", "Jwt:Key is missing")]
    [InlineData("Jwt:Key", "secret-value-of-only-31-bytes..", "Jwt:Key is too short")]
    [InlineData("Jwt:Issuer", "", "Jwt:Issuer is missing")]
    [InlineData("Jwt:Audience", "", "Jwt:Audience is missing")]
    [InlineData("Jwt:ExpireDays", "0", "Jwt:ExpireDays must be")]
    [InlineData("Email:SmtpHost", "smtp.test", "Email:From must be")]
    public void InvalidSetting_StopsStartupWithoutShowingTheValue(string setting, string value, string expectedMessage)
    {
        using var invalidFactory = factory.WithWebHostBuilder(builder => builder.UseSetting(setting, value));

        var exception = Assert.Throws<OptionsValidationException>(() => invalidFactory.CreateClient());

        Assert.StartsWith(expectedMessage, Assert.Single(exception.Failures));
        Assert.DoesNotContain("secret-value", exception.ToString());
    }

    [Fact]
    public void ShortestAllowedKey_Starts()
    {
        using var validFactory = factory.WithWebHostBuilder(builder => builder.UseSetting("Jwt:Key", new string('k', 32)));

        validFactory.CreateClient();
    }
}
