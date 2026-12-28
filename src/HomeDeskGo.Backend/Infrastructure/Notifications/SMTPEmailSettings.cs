using System.Net.Mail;

namespace HomeDeskGo.Backend.Infrastructure.Notifications;

public class SMTPEmailSettings
{
    public string Host { get; set; } = string.Empty;
    public int? Port { get; set; }
    public int SubmissionPort => Port ?? 587;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;

    public bool IsConfigured =>
        Uri.CheckHostName(Host) != UriHostNameType.Unknown &&
        SubmissionPort is > 0 and <= 65535 &&
        MailAddress.TryCreate(SenderEmail, out _) &&
        string.IsNullOrWhiteSpace(UserName) == string.IsNullOrWhiteSpace(Password);
}
