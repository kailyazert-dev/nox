using System.Text;

namespace Nox.Services.Tools;

public class ReadEmailsTool : ITool
{
    // Au-delà, le résultat renvoyé au modèle devient énorme et coûteux en tokens.
    // Le plafond est appliqué ici et pas seulement annoncé dans le schéma : strictModeEnabled
    // est à false côté OpenAiService, donc rien ne garantit que le modèle respecte le schéma.
    private const int MaxCount = 10;
    private const int DefaultCount = 3;

    public string Name => "read_emails";

    public string Description =>
        "Consulte la boîte de réception de l'utilisateur et renvoie le contenu des emails trouvés. " +
        "Tous les critères sont optionnels : sans aucun filtre, l'outil renvoie les derniers emails reçus. " +
        "Utilise 'from' pour un expéditeur précis (ex. « Swile ») et 'query' pour un mot-clé. " +
        "Restitue le contenu des emails tel quel, sans le résumer ni le reformuler, sauf si l'utilisateur demande explicitement un résumé. " +
        "Cet outil lit uniquement : il ne répond pas et n'envoie rien. Pour envoyer, utilise send_email.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "from": { "type": "string", "description": "Expéditeur recherché : nom affiché ou adresse email, même partiel (ex. « Swile »)" },
                "query": { "type": "string", "description": "Mot-clé recherché dans le sujet ou le corps du message" },
                "count": { "type": "integer", "description": "Nombre d'emails à récupérer, du plus récent au plus ancien. Défaut 3, maximum 10." },
                "unread_only": { "type": "boolean", "description": "Ne renvoyer que les emails non lus" },
                "since_days": { "type": "integer", "description": "Ne considérer que les emails reçus depuis ce nombre de jours" }
            },
            "required": []
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var args = new ToolArguments(argumentsJson);
        var from = args.GetString("from");
        var query = args.GetString("query");
        var unreadOnly = args.GetBool("unread_only");
        var sinceDays = args.GetInt("since_days");

        // GetInt renvoie 0 quand le champ est absent : on retombe alors sur la valeur par défaut.
        var requested = args.GetInt("count");
        var count = requested <= 0 ? DefaultCount : Math.Min(requested, MaxCount);

        try
        {
            var emails = await EmailReader.FetchAsync(from, query, count, unreadOnly, sinceDays);

            if (emails.Count == 0)
                return DescribeEmptyResult(from, query, unreadOnly, sinceDays);

            return Format(emails);
        }
        catch (Exception ex)
        {
            // Texte destiné au modèle, pas à l'utilisateur : il doit pouvoir l'expliquer ou se corriger.
            return $"Impossible de lire la boîte de réception : {ex.Message}";
        }
    }

    /// <summary>Met les emails en forme pour le modèle, contenu intégral.</summary>
    /// <remarks>
    /// Les corps ne sont pas tronqués : le modèle doit pouvoir restituer le message entier.
    /// La consigne de restitution est répétée ici, en plus de la <see cref="Description"/> :
    /// elle arrive juste avant que le modèle rédige sa réponse, alors que la description a été
    /// lue bien plus tôt, au moment de choisir l'outil.
    /// </remarks>
    private static string Format(IReadOnlyList<EmailSummary> emails)
    {
        var output = new StringBuilder();
        output.AppendLine($"{emails.Count} email(s) trouvé(s), du plus récent au plus ancien.");
        output.AppendLine("Recopie le contenu ci-dessous intégralement et mot pour mot dans ta réponse. "
            + "Ne le résume pas, ne le raccourcis pas, n'en change pas la formulation — "
            + "sauf si l'utilisateur a explicitement demandé un résumé.");

        for (var i = 0; i < emails.Count; i++)
        {
            var email = emails[i];

            output.AppendLine();
            output.AppendLine($"--- Email {i + 1} ---");
            output.AppendLine($"De : {email.From}");
            output.AppendLine($"Date : {email.Date.ToLocalTime():dd/MM/yyyy HH:mm}");
            output.AppendLine($"Sujet : {email.Subject}");
            output.AppendLine("Contenu :");

            output.AppendLine(email.Body.Length == 0
                ? "(message sans contenu texte — probablement une image ou une pièce jointe seule)"
                : email.Body);
        }

        return output.ToString();
    }

    /// <summary>
    /// Rappelle les critères utilisés quand rien n'est trouvé, pour que le modèle puisse
    /// proposer une recherche plus large au lieu de conclure que la boîte est vide.
    /// </summary>
    private static string DescribeEmptyResult(string from, string query, bool unreadOnly, int sinceDays)
    {
        var criteria = new List<string>();

        if (!string.IsNullOrWhiteSpace(from)) criteria.Add($"expéditeur contenant « {from} »");
        if (!string.IsNullOrWhiteSpace(query)) criteria.Add($"texte contenant « {query} »");
        if (unreadOnly) criteria.Add("non lus uniquement");
        if (sinceDays > 0) criteria.Add($"reçus depuis {sinceDays} jour(s)");

        return criteria.Count == 0
            ? "La boîte de réception est vide."
            : $"Aucun email ne correspond à ces critères : {string.Join(", ", criteria)}. "
              + "Propose à l'utilisateur d'élargir la recherche (orthographe de l'expéditeur, période plus longue).";
    }
}
