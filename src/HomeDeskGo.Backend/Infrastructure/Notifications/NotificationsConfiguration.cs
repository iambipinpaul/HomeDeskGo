using System.Net;
using System.Net.Mail;

namespace HomeDeskGo.Backend.Infrastructure.Notifications;

public static class NotificationsConfiguration
{
    public static IServiceCollection AddNotificationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var section = configuration.GetSection(nameof(SMTPEmailSettings));
        var settings = new SMTPEmailSettings();
        if (!string.IsNullOrWhiteSpace(section[nameof(SMTPEmailSettings.Host)]))
            section.Bind(settings);

        services.AddSingleton(settings);
        services.AddScoped<IEmailService, EmailService>();
        if (!settings.IsConfigured)
            return services;

        services.AddScoped(_ => new SmtpClient(settings.Host, settings.SubmissionPort)
        {
            Credentials = string.IsNullOrWhiteSpace(settings.UserName)
                ? null : new NetworkCredential(settings.UserName, settings.Password),
            EnableSsl = true
        });

        return services;
    }
}
