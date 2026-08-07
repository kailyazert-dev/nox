namespace Nox.Services.Tools;

// Pourquoi un lien profond et pas un appel d'API : WhatsApp n'autorise pas l'envoi libre de
// messages par API. La seule voie officielle (WhatsApp Cloud API de Meta) impose un compte
// Business, un numéro dédié, et n'accepte du texte libre que dans les 24 h suivant un message
// du destinataire — donc inutilisable pour écrire à un contact ordinaire. Le lien profond, lui,
// marche avec n'importe quel contact et sans configuration : il ouvre WhatsApp avec le
// destinataire et le texte déjà remplis, l'utilisateur n'a plus qu'à appuyer sur envoyer.
//
// Conséquence à assumer : cet outil ne CONFIRME jamais qu'un message est parti. Il ne fait
// qu'ouvrir la fenêtre de rédaction. La description ci-dessous le dit explicitement au modèle,
// sinon il annoncerait « c'est envoyé ! » alors que rien ne l'est encore.
//
// C'est aussi pourquoi il n'y a pas de dialogue de confirmation, contrairement à SendSmsTool :
// un SMS part réellement tout seul et a besoin d'un garde-fou, ici le bouton envoyer de WhatsApp
// EST le garde-fou. Un dialogue en plus ne ferait qu'ajouter un clic.
public class SendWhatsAppTool : ITool
{
    public string Name => "send_whatsapp";

    public string Description =>
        "Prépare un message WhatsApp : ouvre WhatsApp avec le destinataire et le texte déjà remplis. " +
        "N'envoie PAS le message — l'utilisateur doit encore appuyer sur le bouton envoyer dans WhatsApp. " +
        "Ne dis donc jamais que le message a été envoyé, dis qu'il est prêt à être envoyé. " +
        "Le numéro doit être précisé explicitement par l'utilisateur dans la conversation, ou provenir de search_contacts. " +
        "Un numéro français écrit en notation locale (06…) est converti automatiquement ; pour un autre pays, " +
        "donne-le au format international (ex. +12025550143).";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "to": { "type": "string", "description": "Numéro du destinataire au format international, avec indicatif pays (ex. +33612345678)" },
                "message": { "type": "string", "description": "Contenu du message WhatsApp" }
            },
            "required": ["to", "message"]
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var args = new ToolArguments(argumentsJson);
        var to = args.GetString("to");
        var message = args.GetString("message");

        if (string.IsNullOrWhiteSpace(to) || string.IsNullOrWhiteSpace(message))
            return "Numéro ou message manquant.";

        // Un « 06… » dicté naturellement devient « +336… » (voir PhoneNumber : la France est le
        // pays par défaut). Une forme non reconnue ressort telle quelle, donc sans « + » — c'est
        // exactement ce que teste le garde-fou ci-dessous.
        var international = PhoneNumber.ToInternational(to);

        // Le « + » est retiré : le schéma d'URL de WhatsApp veut des chiffres seuls.
        var number = new string(international.Where(char.IsDigit).ToArray());

        if (number.Length == 0)
            return $"Le numéro « {to} » ne contient aucun chiffre exploitable.";

        // Pas de « + » en tête après conversion : la forme n'a pas été reconnue (numéro trop
        // court, incomplet, ou étranger écrit en notation locale). Ouvrir une conversation avec
        // un numéro deviné reviendrait à écrire à un inconnu, on rend donc la main au modèle.
        if (!international.StartsWith('+'))
            return $"Le numéro « {to} » n'est pas exploitable tel quel. Demande à l'utilisateur de le donner au format international, avec l'indicatif du pays (par exemple +33 pour la France).";

        // EscapeDataString est indispensable : sans lui, un « & » ou un « # » dans le message
        // couperait l'URL en deux et le texte arriverait tronqué dans WhatsApp.
        var text = Uri.EscapeDataString(message);

        // Deux liens, essayés dans cet ordre :
        //   whatsapp:// ouvre directement l'app installée (Android, WhatsApp Desktop sur Windows) ;
        //   wa.me passe par le navigateur et bascule sur WhatsApp Web — plus lent, mais c'est le
        //   seul chemin qui reste quand l'app n'est pas installée.
        // On ne teste pas « WhatsApp est-il installé ? » à l'avance : la réponse dépend de chaque
        // plateforme (visibilité des paquets Android, registre Windows). Tenter puis se rabattre
        // donne le même résultat sans code spécifique par OS.
        if (await TryOpenAsync($"whatsapp://send?phone={number}&text={text}"))
            return Success(to, "l'application WhatsApp");

        if (await TryOpenAsync($"https://wa.me/{number}?text={text}"))
            return Success(to, "WhatsApp Web dans le navigateur");

        return "Impossible d'ouvrir WhatsApp : ni l'application ni le navigateur n'ont pu être lancés sur cet appareil.";
    }

    // Renvoie false au lieu de laisser passer l'exception : un lien qui échoue n'est pas une
    // panne ici, c'est simplement le signal qu'il faut essayer le suivant. Android lève une
    // ActivityNotFoundException quand rien ne gère le schéma, là où Windows renvoie juste false.
    private static async Task<bool> TryOpenAsync(string url)
    {
        try
        {
            // Launcher touche à l'activité/fenêtre courante : il doit tourner sur le thread UI, or
            // un outil est exécuté depuis la boucle agentique, sur un thread de fond.
            return await MainThread.InvokeOnMainThreadAsync(() => Launcher.Default.TryOpenAsync(new Uri(url)));
        }
        catch
        {
            return false;
        }
    }

    private static string Success(string to, string via) =>
        $"{char.ToUpper(via[0])}{via[1..]} a été ouvert avec le message pré-rempli pour {to}. " +
        "L'utilisateur doit maintenant appuyer sur envoyer dans WhatsApp pour l'expédier.";

}
