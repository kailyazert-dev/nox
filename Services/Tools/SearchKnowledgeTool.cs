using System.Text;
using Nox.Data;
using Nox.Services.Rag;

namespace Nox.Services.Tools;

/// <summary>
/// Expose la base de connaissances au modèle sous forme d'outil. C'est lui qui décide
/// quand consulter les documents, exactement comme pour la météo ou l'envoi d'un email.
/// </summary>
public class SearchKnowledgeTool : ITool
{
    private readonly KnowledgeBase knowledgeBase;

    // La clé API est nécessaire ici aussi : vectoriser la question de l'utilisateur est
    // un appel à l'API d'embeddings.
    public SearchKnowledgeTool(string apiKey) => knowledgeBase = new KnowledgeBase(apiKey);

    public string Name => "search_knowledge";

    // La description est ce qui pilote la décision du modèle : elle doit dire clairement
    // QUAND l'utiliser, et préciser que l'outil renvoie de la matière brute à interpréter
    // et non une réponse toute faite.
    public string Description =>
        "Cherche dans les documents personnels que l'utilisateur a ajoutés à Nox (notes, comptes rendus, fiches, documentation). "
        + "À utiliser dès qu'une question porte sur ses documents, ses projets, ou des informations qu'il a lui-même fournies "
        + "et que tu ne peux pas connaître autrement. "
        + "Renvoie les extraits les plus pertinents, à interpréter et citer — jamais une réponse rédigée. "
        + "Chaque extrait indique le document_id de sa source, à réutiliser tel quel si l'utilisateur demande de modifier ce document (update_knowledge).";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "query": { "type": "string", "description": "Ce que l'on cherche, formulé en mots-clés ou en question complète" }
            },
            "required": ["query"]
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var query = new ToolArguments(argumentsJson).GetString("query");

        if (string.IsNullOrWhiteSpace(query))
            return "Aucune requête fournie.";

        var hits = await knowledgeBase.SearchAsync(query);

        // Message explicite plutôt qu'une chaîne vide : le modèle doit comprendre que la
        // recherche a bien eu lieu et n'a rien donné, pour ne pas inventer de contenu.
        if (hits.Count == 0)
            return "Aucun extrait pertinent trouvé dans les documents de l'utilisateur. "
                 + "Ne devine pas leur contenu : dis-lui que tu n'as rien trouvé.";

        var titles = await ChatDatabase.Shared.GetDocumentTitlesAsync();

        var builder = new StringBuilder();
        builder.AppendLine($"{hits.Count} extrait(s) trouvé(s) pour « {query} » :");

        foreach (var hit in hits)
        {
            var title = titles.GetValueOrDefault(hit.Chunk.DocumentId, "document inconnu");

            // On indique la source et le score : le modèle peut ainsi citer le document
            // d'origine et nuancer si la pertinence est faible. Le document_id, lui, est
            // ce qui rend une mise à jour possible : sans lui, le modèle n'a aucun moyen
            // de désigner le document à modifier et ne peut qu'en créer un nouveau.
            builder.AppendLine();
            builder.AppendLine($"--- {title} (document_id {hit.Chunk.DocumentId}, extrait {hit.Chunk.Ordinal + 1}, pertinence {hit.Score:0.00}) ---");
            builder.AppendLine(hit.Chunk.Text);
        }

        return builder.ToString();
    }
}
