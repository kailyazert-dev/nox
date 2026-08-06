using Nox.Data;
using Nox.Models;
using Nox.Services.Rag;

namespace Nox.Services.Tools;

/// <summary>
/// Troisième outil du RAG, après la recherche et la création : modifie un document
/// existant au lieu d'en créer un deuxième qui ferait doublon.
/// </summary>
/// <remarks>
/// Les deux modes portent le nom de l'INTENTION de l'utilisateur (« enrichir »,
/// « fusionner ») et non de l'opération technique (ajouter, remplacer). C'est délibéré :
/// le modèle choisit son mode en lisant <see cref="Description"/>, et il reconnaît bien
/// mieux une intention formulée comme l'utilisateur la formule. Des noms techniques
/// laissent passer des « corrige ma fiche » en simple ajout, ce qui laisserait
/// l'information fausse en place juste au-dessus de la bonne.
/// </remarks>
public class UpdateKnowledgeTool : ITool
{
    // Même longueur d'aperçu que SaveKnowledgeTool, pour la même raison : le contenu
    // peut faire plusieurs milliers de caractères et la popup deviendrait illisible.
    private const int PreviewLength = 300;

    /// <summary>Ajoute du contenu sans toucher à l'existant (« enrichis », « complète »).</summary>
    private const string EnrichMode = "enrich";

    /// <summary>Réécrit tout ou partie du document (« fusionne », « corrige »).</summary>
    private const string MergeMode = "merge";

    // En dessous de cette proportion de la taille actuelle, la réécriture est signalée
    // comme suspecte dans la popup. « merge » est le seul mode qui puisse perdre du
    // contenu, et sa façon d'échouer est toujours la même : le modèle n'a lu qu'une partie
    // du document (search_knowledge n'en renvoie que quelques extraits) et le réécrit
    // amputé, en croyant l'avoir intégré en entier. Un texte nettement plus court est la
    // signature de ce cas — c'est un signal pour l'utilisateur, pas un refus.
    private const double ShrinkWarningRatio = 0.7;

    private readonly KnowledgeBase knowledgeBase;

    // Comme les deux autres outils du RAG : modifier un document impose de re-vectoriser
    // son texte, donc un appel à l'API d'embeddings.
    public UpdateKnowledgeTool(string apiKey) => knowledgeBase = new KnowledgeBase(apiKey);

    public string Name => "update_knowledge";

    // Cette description doit faire comprendre deux choses au modèle : QUAND préférer cet
    // outil à save_knowledge (sinon il crée un nouveau document par réflexe, et la base
    // finit avec trois fiches sur le même sujet sans qu'on sache laquelle est à jour), et
    // LEQUEL des deux modes correspond à la demande. D'où les verbes de l'utilisateur cités
    // littéralement : c'est ce qui rattache « enrichis » à enrich et « fusionne » à merge.
    public string Description =>
        "Modifie un document existant des documents personnels de l'utilisateur, au lieu d'en créer un second qui ferait doublon. "
        + "Deux modes, à choisir selon l'intention de l'utilisateur :\n"
        + "- « enrich » AJOUTE ton texte à la fin du document sans toucher à ce qu'il contient déjà. "
        + "C'est le mode des demandes du type « enrichis », « ajoute à », « complète », « rajoute ». "
        + "Donne uniquement le texte nouveau, pas le document entier.\n"
        + "- « merge » RÉÉCRIT tout ou partie du document en y intégrant l'information nouvelle, "
        + "ce qui permet de corriger ou remplacer ce qui s'y trouve. C'est le mode des demandes du type "
        + "« fusionne », « corrige », « mets à jour », « remplace », et le seul valable quand l'information nouvelle "
        + "contredit le document existant. Donne le texte COMPLET du document réécrit : tout ce que tu omets est définitivement perdu, "
        + "donc n'utilise ce mode que si tu as lu l'intégralité du document.\n"
        + "En cas de doute entre les deux, choisis « enrich » : il ne détruit rien.\n"
        + "Le paramètre facultatif absorb_document_id supprime en plus un autre document dont tu viens d'intégrer le contenu, "
        + "ce qui permet de réunir deux fiches redondantes en une seule. "
        + "Récupère les document_id avec search_knowledge. À utiliser uniquement à la demande de l'utilisateur, jamais de ta propre initiative.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "document_id": { "type": "integer", "description": "Identifiant du document à modifier, tel que renvoyé par search_knowledge" },
                "mode": { "type": "string", "enum": ["enrich", "merge"], "description": "enrich pour ajouter du contenu sans rien modifier, merge pour réécrire tout ou partie du document" },
                "content": { "type": "string", "description": "Le texte nouveau à ajouter (mode enrich) ou le texte complet du document réécrit (mode merge)" },
                "absorb_document_id": { "type": "integer", "description": "Facultatif : identifiant d'un second document, supprimé après la mise à jour, une fois son contenu intégré. Sert à réunir deux documents redondants en un seul." }
            },
            "required": ["document_id", "mode", "content"]
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var args = new ToolArguments(argumentsJson);
        var documentId = args.GetInt("document_id");
        var mode = NormalizeMode(args.GetString("mode"));
        var content = args.GetString("content").Trim();
        var absorbedId = args.GetInt("absorb_document_id");

        if (string.IsNullOrWhiteSpace(content))
            return "Contenu vide : rien à écrire dans le document.";

        // Pas de mode par défaut : deviner « enrich » masquerait une intention de correction
        // (le document garderait l'information fausse en plus de la bonne), et deviner
        // « merge » détruirait du contenu que le modèle voulait conserver. Un aller-retour
        // perdu vaut mieux que l'une ou l'autre de ces deux erreurs silencieuses.
        if (mode is null)
            return $"Mode manquant ou inconnu. Utilise « {EnrichMode} » pour ajouter du contenu sans toucher à l'existant, "
                 + $"ou « {MergeMode} » pour réécrire tout ou partie du document, puis rappelle l'outil.";

        var document = await ChatDatabase.Shared.FindDocumentAsync(documentId);

        // Le modèle peut inventer un identifiant, ou viser un document supprimé depuis.
        // On le lui dit au lieu de laisser passer une écriture sur autre chose.
        if (document is null)
            return $"Aucun document ne porte l'identifiant {documentId}. "
                 + "Utilise search_knowledge pour retrouver le bon document_id, ou save_knowledge s'il faut le créer.";

        // Ajouter du texte suppose de connaître celui qui est déjà là. Les documents
        // ingérés avant l'ajout de la colonne Content n'ont pas cette information : leur
        // texte n'existe que sous forme de morceaux qui se chevauchent, donc impossible
        // à reconstituer. La réécriture, elle, reste possible : elle n'a besoin de rien.
        if (mode == EnrichMode && !document.CanBeUpdated)
            return $"Le document « {document.Title} » a été importé avant que Nox conserve le texte intégral : "
                 + "on ne peut rien y ajouter, faute de savoir ce qu'il contient déjà. "
                 + $"Utilise search_knowledge pour lire ce qu'il contient, puis le mode « {MergeMode} » avec le texte complet réécrit.";

        // On résout le document absorbé AVANT toute écriture : mieux vaut échouer
        // maintenant que se retrouver avec un document mis à jour et un doublon toujours là.
        KnowledgeDocument? absorbed = null;

        if (absorbedId > 0 && absorbedId != documentId)
        {
            absorbed = await ChatDatabase.Shared.FindDocumentAsync(absorbedId);

            if (absorbed is null)
                return $"Aucun document ne porte l'identifiant {absorbedId} (absorb_document_id). "
                     + "Vérifie l'identifiant, ou rappelle l'outil sans ce paramètre pour mettre à jour le document sans rien supprimer.";
        }

        var newText = mode == EnrichMode
            ? $"{document.Content.TrimEnd()}\n\n{content}"
            : content;

        var confirmed = await DialogService.ConfirmAsync(
            mode == EnrichMode ? "Enrichir un document" : "Réécrire un document",
            BuildConfirmationMessage(document, mode, content, absorbed),
            mode == EnrichMode ? "Enrichir" : "Réécrire", "Annuler");

        if (!confirmed)
            return "L'utilisateur a refusé la mise à jour de ce document.";

        try
        {
            await knowledgeBase.ReplaceTextAsync(document, newText);

            // La suppression du doublon vient après la mise à jour, et seulement si elle
            // a réussi : sinon on aurait détruit le second document sans avoir sauvegardé
            // son contenu dans le premier, donc perdu l'information pour de bon.
            if (absorbed is not null)
                await ChatDatabase.Shared.DeleteDocumentAsync(absorbed);

            var action = mode == EnrichMode ? "enrichi" : "réécrit";

            var summary = absorbed is null
                ? $"Document « {document.Title} » {action} ({document.ChunkCount} extrait(s))."
                : $"Documents réunis : « {document.Title} » {action} ({document.ChunkCount} extrait(s)) "
                  + $"et « {absorbed.Title} » supprimé.";

            // Même consigne que pour l'enregistrement : sans elle, le modèle recopie tout
            // le document réécrit dans sa réponse, que l'utilisateur vient de valider.
            return summary + " Confirme-le brièvement à l'utilisateur sans recopier le contenu.";
        }
        catch (Exception ex)
        {
            return $"Échec de la mise à jour : {ex.Message}";
        }
    }

    // Ramène ce que le modèle a envoyé à l'un des deux modes, ou null s'il est inintelligible.
    // Les synonymes sont tolérés (le modèle propose parfois « append » ou « rewrite », plus
    // proches du vocabulaire habituel des API) : refuser pour ce seul motif coûterait un
    // aller-retour complet alors que l'intention ne fait aucun doute.
    private static string? NormalizeMode(string mode) => mode.Trim().ToLowerInvariant() switch
    {
        EnrichMode or "append" or "add" => EnrichMode,
        MergeMode or "replace" or "rewrite" => MergeMode,
        _ => null,
    };

    // Le dialogue doit dire ce qui va être PERDU, pas seulement ce qui va être écrit :
    // « merge » efface tout l'ancien texte et il n'existe aucune annulation.
    private static string BuildConfirmationMessage(
        KnowledgeDocument document,
        string mode,
        string content,
        KnowledgeDocument? absorbed)
    {
        var preview = content.Length > PreviewLength
            ? content[..PreviewLength] + "…"
            : content;

        var action = mode == EnrichMode
            ? $"Ajouter {content.Length} caractères à la fin de « {document.Title} » ?\n"
              + "Son contenu actuel n'est pas modifié."
            : $"Réécrire entièrement « {document.Title} » ({document.ChunkCount} extrait(s)) "
              + $"avec un nouveau texte de {content.Length} caractères ?\n"
              + "L'ancien contenu sera définitivement perdu."
              + ShrinkWarning(document, content);

        var absorbedNotice = absorbed is null
            ? string.Empty
            : $"\nLe document « {absorbed.Title} » sera ensuite supprimé.\n";

        return $"{action}\n{absorbedNotice}\n{preview}";
    }

    // Le seul cas où Nox peut détruire du contenu sans s'en rendre compte : il n'a lu
    // qu'une partie du document (search_knowledge n'en renvoie que quelques extraits) et le
    // réécrit amputé du reste. On ne peut pas le détecter à coup sûr, mais un texte
    // nettement plus court en est le symptôme, et c'est l'utilisateur qui est le mieux
    // placé pour trancher — d'où un avertissement dans la popup plutôt qu'un refus.
    private static string ShrinkWarning(KnowledgeDocument document, string content)
    {
        // Sans texte intégral connu, il n'y a rien à comparer (ancien document).
        if (!document.CanBeUpdated || content.Length >= document.Content.Length * ShrinkWarningRatio)
            return string.Empty;

        return $"\n\n⚠ Attention : le nouveau texte est nettement plus court que l'actuel "
             + $"({document.Content.Length} → {content.Length} caractères). "
             + "Nox n'a peut-être pas lu tout le document avant de le réécrire. "
             + "Vérifie le contenu actuel dans Réglages → Documents avant de valider.";
    }
}
