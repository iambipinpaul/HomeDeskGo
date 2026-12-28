namespace HomeDeskGo.Backend.Infrastructure.Notifications;

public interface IEmailService
{
    bool IsEnabled { get; }
    public Task SendEmailAsync(string email, string subject, string htmlMessage, CancellationToken cancellationToken);
}
