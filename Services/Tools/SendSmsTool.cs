#if ANDROID
using Android.Telephony;
#endif

namespace Nox.Services.Tools;

#if ANDROID
public class SendSmsPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        new[] { (Android.Manifest.Permission.SendSms, true) };
}
#endif

public class SendSmsTool : ITool
{
    public string Name => "send_sms";

    public string Description =>
        "Envoie un SMS depuis le téléphone de l'utilisateur. Fonctionne uniquement sur la version Android de Nox. Le numéro de destinataire doit toujours être précisé explicitement par l'utilisateur dans la conversation.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "to": { "type": "string", "description": "Numéro de téléphone du destinataire" },
                "message": { "type": "string", "description": "Contenu du SMS" }
            },
            "required": ["to", "message"]
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
#if ANDROID
        var args = new ToolArguments(argumentsJson);
        var to = args.GetString("to");
        var message = args.GetString("message");

        if (string.IsNullOrWhiteSpace(to) || string.IsNullOrWhiteSpace(message))
            return "Numéro ou message manquant.";

        var confirmed = await DialogService.ConfirmAsync(
            "Confirmer l'envoi du SMS",
            $"Envoyer un SMS à {to} ?\n\n{message}",
            "Envoyer", "Annuler");

        if (!confirmed)
            return "L'utilisateur a refusé l'envoi de ce SMS.";

        var status = await Permissions.RequestAsync<SendSmsPermission>();
        if (status != PermissionStatus.Granted)
            return "Permission d'envoyer des SMS refusée par l'utilisateur.";

        try
        {
#pragma warning disable CA1422 // SmsManager.Default est obsolète depuis Android 31 mais reste fonctionnel ; pas de remplacement direct vérifié.
            var smsManager = SmsManager.Default;
#pragma warning restore CA1422
            if (smsManager is null)
                return "Impossible d'accéder au service SMS sur cet appareil.";

            smsManager.SendTextMessage(to, null, message, null, null);
            return "SMS envoyé avec succès.";
        }
        catch (Exception ex)
        {
            return $"Échec de l'envoi du SMS : {ex.Message}";
        }
#else
        await Task.CompletedTask;
        return "L'envoi de SMS n'est disponible que depuis la version Android de Nox, pas sur cet appareil.";
#endif
    }
}
