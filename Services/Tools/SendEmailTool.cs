namespace Nox.Services.Tools;

public class SendEmailTool : ITool
{
    public string Name => "send_email";

    public string Description =>
        "Envoie un email pour le compte de l'utilisateur. Le destinataire doit toujours être précisé explicitement par l'utilisateur dans la conversation.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "to": { "type": "string", "description": "Adresse email du destinataire" },
                "subject": { "type": "string", "description": "Sujet de l'email" },
                "body": { "type": "string", "description": "Corps du message" }
            },
            "required": ["to", "subject", "body"]
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var args = new ToolArguments(argumentsJson);
        var to = args.GetString("to");
        var subject = args.GetString("subject");
        var body = args.GetString("body");

        if (string.IsNullOrWhiteSpace(to))
            return "Adresse du destinataire manquante : demande-la à l'utilisateur avant d'envoyer.";

        var confirmed = await DialogService.ConfirmAsync(
            "Confirmer l'envoi",
            $"Envoyer un email à {to} ?\n\nSujet : {subject}\n\n{body}",
            "Envoyer", "Annuler");

        if (!confirmed)
            return "L'utilisateur a refusé l'envoi de cet email.";

        try
        {
            await EmailSender.SendAsync(to, subject, body);
            return "Email envoyé avec succès.";
        }
        catch (Exception ex)
        {
            return $"Échec de l'envoi de l'email : {ex.Message}";
        }
    }
}
