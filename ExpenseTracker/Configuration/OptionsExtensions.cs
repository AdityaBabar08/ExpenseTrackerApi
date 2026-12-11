using System.Text;
using MimeKit;
using Npgsql;

namespace ExpenseTracker.Configuration;

public static class OptionsExtensions
{
    // Registers the app's settings and checks them when it starts. A bad deployment then fails immediately with a clear
    // message, instead of starting normally and returning errors to users. The messages never contain the values.
    public static IServiceCollection AddValidatedOptions(this IServiceCollection services)
    {
        services.AddOptions<ConnectionStringOptions>()
            .BindConfiguration("ConnectionStrings")
            .Validate(o => !string.IsNullOrWhiteSpace(o.DefaultConnection),
                "ConnectionStrings:DefaultConnection is missing. Set the ConnectionStrings__DefaultConnection environment variable, or use dotnet user-secrets during development.")
            .Validate(o => string.IsNullOrWhiteSpace(o.DefaultConnection) || IsValidConnectionString(o.DefaultConnection),
                "ConnectionStrings:DefaultConnection is not valid. Use the format Host=...;Database=...;Username=...;Password=... and not a postgres:// URL.")
            .ValidateOnStart();

        services.AddOptions<JwtOptions>()
            .BindConfiguration("Jwt")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Key),
                "Jwt:Key is missing. Set the Jwt__Key environment variable, or use dotnet user-secrets during development.")
            .Validate(o => string.IsNullOrWhiteSpace(o.Key) || Encoding.UTF8.GetByteCount(o.Key) >= JwtOptions.MinKeyBytes,
                $"Jwt:Key is too short. It must be at least {JwtOptions.MinKeyBytes} bytes.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Issuer), "Jwt:Issuer is missing.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Audience), "Jwt:Audience is missing.")
            .Validate(o => o.ExpireDays is > 0 and <= 365, "Jwt:ExpireDays must be more than 0 and at most 365.")
            .ValidateOnStart();

        services.AddOptions<EmailOptions>()
            .BindConfiguration("Email")
            .Validate(o => !o.IsEnabled || MailboxAddress.TryParse(o.From, out _),
                "Email:From must be a valid email address when Email:SmtpHost is set.")
            .ValidateOnStart();

        return services;
    }

    private static bool IsValidConnectionString(string connectionString)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(new NpgsqlConnectionStringBuilder(connectionString).Host);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            return false;
        }
    }
}
