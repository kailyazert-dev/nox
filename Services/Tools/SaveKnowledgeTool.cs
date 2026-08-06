using System.Text;
using Nox.Services.Rag;

namespace Nox.Services.Tools;

/// <summary>
/// Pendant en écriture de <see cref="SearchKnowledgeTool"/> : permet au modèle d'enregistrer
/// du texte dans la base de connaissances, typiquement la synthèse d'une recherche web que
/// l'utilisateur veut conserver.
/// </summary>
public class SaveKnowledgeTool : ITool
{
    // Longueur de l'aperçu affiché dans la popup de confirmation. Le contenu peut faire
    // plusieurs milliers de caractères : l'afficher en entier rendrait la boîte de dialogue
    // illisible, voire plus haute que l'écran sur mobile.
    private const int PreviewLength = 300;

    // Nombre de documents proches signalés au modèle, et longueur du contenu montré pour
    // chacun. Les deux sont plafonnés parce que ce texte part dans le contexte du modèle :
    // renvoyer trois documents entiers coûterait plus cher que la sauvegarde elle-même.
    private const int MaxSimilarShown = 2;
    private const int ExistingContentLength = 2000;

    private readonly KnowledgeBase knowledgeBase;

    // Même raison que pour la recherche : enregistrer un document implique de le vectoriser,
    // donc un appel à l'API d'embeddings.
    public SaveKnowledgeTool(string apiKey) => knowledgeBase = new KnowledgeBase(apiKey);

    public string Name => "save_knowledge";

    // Cette description est le seul garde-fou côté modèle. Les deux phrases importantes sont
    // la demande explicite (sinon Nox archiverait spontanément tout ce qu'il rédige) et le
    // contenu autonome (un extrait retrouvé dans six mois n'aura plus la conversation autour).
    public string Description =>
        "Enregistre un texte dans les documents personnels de l'utilisateur, pour qu'il reste consultable plus tard via search_knowledge. "
        + "À utiliser uniquement quand l'utilisateur demande explicitement de retenir, sauvegarder, mémoriser ou archiver une information "
        + "(par exemple le résultat d'une recherche web). N'enregistre jamais de ta propre initiative. "
        + "Le contenu doit être rédigé pour être compris seul, sans le contexte de la conversation en cours. "
        + "Cet outil CRÉE un document : si l'information complète ou corrige un document déjà présent, utilise update_knowledge à la place.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "title": { "type": "string", "description": "Titre court et descriptif du document, tel qu'il apparaîtra dans la liste des documents" },
                "content": { "type": "string", "description": "Le texte complet à enregistrer, rédigé pour être compris sans le contexte de la conversation" },
                "force": { "type": "boolean", "description": "Facultatif : à mettre à true uniquement pour créer le document malgré un document proche déjà signalé, quand tu as vérifié que le sujet est réellement différent" }
            },
            "required": ["title", "content"]
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var args = new ToolArguments(argumentsJson);
        var title = args.GetString("title").Trim();
        var content = args.GetString("content").Trim();

        // Pas de titre de repli automatique : un document nommé « sans titre » est
        // introuvable dans la liste des réglages. Mieux vaut faire redemander le modèle.
        if (string.IsNullOrWhiteSpace(title))
            return "Titre manquant : propose un titre court et descriptif, puis rappelle l'outil.";

        if (string.IsNullOrWhiteSpace(content))
            return "Contenu vide : rien à enregistrer.";

        // Détection du doublon AVANT toute écriture, et avant même de déranger l'utilisateur
        // avec une popup. Sans ce garde-fou, chaque « retiens que… » sur un sujet déjà couvert
        // ajoute une fiche de plus : la base grossit pour rien, et surtout on se retrouve avec
        // deux documents qui se contredisent sans qu'aucun n'indique lequel est à jour.
        if (!args.GetBool("force"))
        {
            var similar = await knowledgeBase.FindSimilarDocumentsAsync(content);

            if (similar.Count > 0)
                return DescribeExistingDocuments(similar);
        }

        var preview = content.Length > PreviewLength
            ? content[..PreviewLength] + "…"
            : content;

        // Confirmation obligatoire, comme pour l'envoi d'un email : l'enregistrement est
        // payant (vectorisation) et il n'existe aucune annulation — seule la suppression
        // manuelle depuis Réglages → Documents permet de revenir en arrière.
        var confirmed = await DialogService.ConfirmAsync(
            "Enregistrer dans les documents",
            $"Créer le document « {title} » ({content.Length} caractères) ?\n\n{preview}",
            "Enregistrer", "Annuler");

        if (!confirmed)
            return "L'utilisateur a refusé l'enregistrement de ce document.";

        try
        {
            // SourcePath n'est pas un chemin de fichier ici : le texte vient du modèle et
            // non du disque. La colonne sert alors à distinguer, dans la liste, ce que Nox
            // a rédigé de ce que l'utilisateur a importé lui-même.
            var document = await knowledgeBase.IngestTextAsync(title, "Généré par Nox", content);

            // On précise au modèle de ne pas répéter le contenu : sans ça il a tendance à
            // recopier toute la synthèse dans sa réponse, que l'utilisateur vient de lire.
            return $"Document « {document.Title} » enregistré ({document.ChunkCount} extrait(s)). "
                 + "Confirme-le brièvement à l'utilisateur sans recopier le contenu.";
        }
        catch (Exception ex)
        {
            return $"Échec de l'enregistrement : {ex.Message}";
        }
    }

    // On rend la main au modèle plutôt que de décider ici : le calcul de similarité sait
    // seulement que deux textes parlent du même SUJET, pas s'ils disent la même chose. Un
    // doublon, un complément et une contradiction ont tous un score élevé — seul le modèle,
    // qui lit les deux textes, peut faire la différence, et l'utilisateur tranche ensuite
    // dans la popup de confirmation d'update_knowledge.
    private static string DescribeExistingDocuments(List<SimilarDocument> similar)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Enregistrement suspendu : la base contient déjà un document sur ce sujet. Rien n'a été écrit.");

        foreach (var match in similar.Take(MaxSimilarShown))
        {
            var existing = match.Document.Content;

            var shown = existing.Length switch
            {
                0 => "(texte non disponible : document importé avant que Nox conserve le contenu intégral — "
                     + "utilise search_knowledge pour en lire des extraits)",
                > ExistingContentLength => existing[..ExistingContentLength] + "… (tronqué)",
                _ => existing,
            };

            builder.AppendLine();
            builder.AppendLine($"--- document_id {match.Document.Id} : « {match.Document.Title} » (ressemblance {match.Score:0.00}) ---");
            builder.AppendLine(shown);
        }

        builder.AppendLine();
        builder.AppendLine("Compare ce qui précède avec le texte que tu voulais enregistrer, puis :");
        builder.AppendLine("- s'il apporte une information nouvelle au document existant → update_knowledge en mode « enrich » ;");
        builder.AppendLine("- s'il corrige ou contredit le document existant → update_knowledge en mode « merge », avec le texte complet réécrit ;");
        builder.AppendLine("- s'il ne fait que répéter le document existant → n'écris rien, et dis à l'utilisateur que l'information est déjà enregistrée ;");
        builder.AppendLine("- si le sujet est réellement différent → rappelle save_knowledge avec force à true.");

        return builder.ToString();
    }
}
