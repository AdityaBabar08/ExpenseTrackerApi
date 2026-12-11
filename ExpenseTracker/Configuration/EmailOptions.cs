namespace ExpenseTracker.Configuration;

// The "Email" section of the configuration. Alert emails are turned off when SmtpHost is empty.
public class EmailOptions
{
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;

    // Only turn this off for a local test inbox. The password is never sent without TLS unless this is off.
    public bool UseTls { get; set; } = true;

    public string? Username { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = string.Empty;

    public bool IsEnabled => !string.IsNullOrEmpty(SmtpHost);
}
