using System.Text;
using Nox.Data;
using Nox.Models;

// Lève l'ambiguïté avec le Contact de MAUI (accès au carnet d'adresses de l'appareil).
using Contact = Nox.Models.Contact;

namespace Nox.Services.Tools;

/// <summary>
/// Lecture du répertoire personnel. C'est cet outil qui permet de dire « écris à Marie »
/// plutôt que de dicter une adresse ou un numéro à chaque envoi.
/// </summary>
public class SearchContactsTool : ITool
{
    // Plafond de fiches renvoyées : ce texte part dans le contexte du modèle, une recherche
    // trop large ne doit pas y déverser tout le répertoire.
    private const int MaxResults = 10;

    public string Name => "search_contacts";

    // La dernière phrase est le vrai garde-fou : sans elle, le modèle invente volontiers un
    // numéro plausible quand la recherche ne donne rien, et l'envoi part chez un inconnu.
    public string Description =>
        "Cherche une fiche dans le répertoire personnel de l'utilisateur et renvoie son nom, son surnom, son e-mail et son téléphone. "
        + "Utilise cet outil dès que l'utilisateur désigne quelqu'un par son prénom, son nom ou son surnom au lieu de donner une adresse ou un numéro, "
        + "avant d'appeler send_email, send_sms ou send_whatsapp. "
        + "Laisse « query » vide pour lister tout le répertoire. "
        + "Si aucune fiche ne correspond, demande ses coordonnées à l'utilisateur : n'invente jamais une adresse ou un numéro.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "query": { "type": "string", "description": "Nom, surnom, e-mail ou numéro à chercher, même partiel. Laisser vide pour lister tout le répertoire." }
            },
            "required": []
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var query = new ToolArguments(argumentsJson).GetString("query").Trim();

        var contacts = await ChatDatabase.Shared.GetContactsAsync();

        if (contacts.Count == 0)
            return "Le répertoire est vide. Propose à l'utilisateur d'ajouter la fiche via Réglages → Contacts, ou de te dicter les coordonnées.";

        var matches = string.IsNullOrEmpty(query)
            ? contacts
            : contacts.Where(contact => Matches(contact, query)).ToList();

        if (matches.Count == 0)
            return $"Aucune fiche ne correspond à « {query} ». Demande ses coordonnées à l'utilisateur plutôt que de les deviner.";

        var builder = new StringBuilder();
        builder.AppendLine($"{matches.Count} fiche(s) trouvée(s) :");

        foreach (var contact in matches.Take(MaxResults))
        {
            // L'identifiant est donné pour que save_contact puisse viser CETTE fiche lors
            // d'une mise à jour, au lieu d'en créer une seconde du même nom.
            builder.AppendLine();
            builder.AppendLine($"contact_id {contact.Id} : {contact.Name}");

            if (!string.IsNullOrWhiteSpace(contact.Nickname))
                builder.AppendLine($"  surnom : {contact.Nickname}");

            // Un champ vide est signalé explicitement plutôt qu'omis : « non renseigné » dit
            // au modèle qu'il faut demander l'information, une ligne absente le laisserait
            // croire à un oubli de l'outil.
            builder.AppendLine($"  e-mail : {Or(contact.Email, "non renseigné")}");
            builder.AppendLine($"  téléphone : {Or(contact.Phone, "non renseigné")}");
        }

        if (matches.Count > MaxResults)
            builder.AppendLine($"\n… et {matches.Count - MaxResults} autre(s). Affine la recherche pour les voir.");

        return builder.ToString();
    }

    // Recherche sur les quatre champs, sans tenir compte de la casse : l'utilisateur écrit
    // « marie » et la fiche dit « Marie ». Les accents, eux, ne sont pas normalisés — une
    // recherche « Chloe » ne trouvera pas « Chloé », mais le modèle sait reformuler.
    private static bool Matches(Contact contact, string query) =>
        Contains(contact.Name, query)
        || Contains(contact.Nickname, query)
        || Contains(contact.Email, query)
        || Contains(contact.Phone, query);

    private static bool Contains(string field, string query) =>
        !string.IsNullOrWhiteSpace(field)
        && field.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string Or(string value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}
