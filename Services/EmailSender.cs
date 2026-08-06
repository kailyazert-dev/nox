using System.Net;
using System.Net.Mail;

namespace Nox.Services;

public static class EmailSender
{
    public static async Task SendAsync(string to, string subject, string body)
    {
        var senderEmail = Preferences.Default.Get(SettingsKeys.GmailAddress, string.Empty);
        var appPassword = await SecureStorage.Default.GetAsync(SettingsKeys.GmailAppPasswordSecureKey);

        if (string.IsNullOrWhiteSpace(senderEmail) || string.IsNullOrWhiteSpace(appPassword))
            throw new InvalidOperationException("Aucun compte Gmail configuré. Renseigne-le dans Paramètres > Application.");

        using var client = new SmtpClient("smtp.gmail.com", 587)
        {
            Credentials = new NetworkCredential(senderEmail, appPassword),
            EnableSsl = true,
        };

        using var message = new MailMessage(senderEmail, to, subject, body);
        await client.SendMailAsync(message);
    }
}
