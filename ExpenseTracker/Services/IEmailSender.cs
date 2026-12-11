namespace ExpenseTracker.Services;

public interface IEmailSender
{
    // Throws when the email could not be handed over to the mail server.
    Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken);
}
