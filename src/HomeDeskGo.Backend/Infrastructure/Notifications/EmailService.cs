using System.Net.Mail;

namespace HomeDeskGo.Backend.Infrastructure.Notifications;

public class EmailService(SMTPEmailSettings smtpEmailSettings, SmtpClient? smtpClient = null) : IEmailService
{
    public bool IsEnabled => smtpClient is not null;

    public async Task SendEmailAsync(string email, string subject, string htmlMessage,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (smtpClient is null)
            throw new InvalidOperationException("Email delivery is disabled.");

        using var message = new MailMessage();
        message.From = new MailAddress(smtpEmailSettings.SenderEmail, smtpEmailSettings.SenderName);
        message.To.Add(new MailAddress(email));
        message.Subject = subject;
        message.Body = htmlMessage;
        message.IsBodyHtml = true;
        await smtpClient.SendMailAsync(message, cancellationToken);
    }
}
