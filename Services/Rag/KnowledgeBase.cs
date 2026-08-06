// Façade du RAG, et le seul fichier de ce dossier que le reste de l'app appelle : combine
// le découpage, les embeddings et SQLite pour offrir trois opérations, ingérer un document,
// chercher dedans, et remplacer le texte d'un document existant. La recherche compare la
// question à tous les morceaux, sans index.

using Nox.Data;
using Nox.Models;

namespace Nox.Services.Rag;

/// <summary>Un morceau retrouvé par la recherche, avec son score de pertinence.</summary>
public record SearchHit(DocumentChunk Chunk, float Score);

/// <summary>
/// Un document dont le contenu recouvre celui d'un texte donné, avec le score de son
/// morceau le plus ressemblant. Sert à repérer les doublons avant de les créer.
/// </summary>
public record SimilarDocument(KnowledgeDocument Document, float Score);

/// <summary>
/// Le chef d'orchestre du RAG. Il assemble les trois briques (découpage, embeddings,
/// base SQLite) en trois opérations : ingérer un document, chercher dedans, et remplacer
/// le texte d'un document existant.
/// </summary>
public class KnowledgeBase
{
    /// <summary>Nombre d'extraits renvoyés au modèle. Assez pour couvrir, assez peu pour ne pas noyer le contexte.</summary>
    public const int DefaultTopK = 5;

    // En dessous de ce score, l'extrait est du bruit : la similarité cosinus renvoie
    // toujours *quelque chose*, même pour deux textes sans aucun rapport. Sans ce seuil,
    // une question hors sujet ramènerait les 5 morceaux « les moins pires » et le modèle
    // les traiterait comme pertinents.
    private const float MinimumSimilarity = 0.25f;

    /// <summary>
    /// Seuil au-delà duquel deux textes sont considérés comme parlant de la même chose.
    /// Bien plus haut que <see cref="MinimumSimilarity"/>, qui compare une question courte
    /// à un extrait : ici on compare deux extraits de même nature et de même longueur, les
    /// scores sont donc naturellement beaucoup plus élevés.
    /// </summary>
    /// <remarks>
    /// ATTENTION à ce que ce score veut dire : « même sujet », et non « même information ».
    /// Deux textes qui se contredisent (« la réunion est le mardi » / « la réunion n'est
    /// plus le mardi ») se ressemblent énormément pour le cosinus. Ce seuil sert donc
    /// uniquement à SIGNALER un recouvrement ; c'est au modèle, qui lit les deux textes,
    /// de dire s'il s'agit d'un doublon, d'un complément ou d'une contradiction.
    /// </remarks>
    private const float DuplicateSimilarity = 0.85f;

    private readonly EmbeddingService embeddings;

    public KnowledgeBase(string apiKey) => embeddings = new EmbeddingService(apiKey);

    /// <summary>
    /// Découpe, vectorise et enregistre un document. Opération payante et lente
    /// (un aller-retour réseau par lot de 50 morceaux) mais faite une seule fois.
    /// </summary>
    public async Task<KnowledgeDocument> IngestTextAsync(string title, string sourcePath, string text)
    {
        var chunks = TextChunker.Split(text);

        if (chunks.Count == 0)
            throw new InvalidOperationException("Le fichier ne contient aucun texte exploitable.");

        // On vectorise AVANT d'écrire en base : si l'appel API échoue (clé invalide, réseau
        // coupé), aucun document orphelin sans morceaux ne reste enregistré.
        var vectors = await embeddings.EmbedManyAsync(chunks);

        var document = new KnowledgeDocument
        {
            Title = title,
            SourcePath = sourcePath,
            ChunkCount = chunks.Count,
            AddedAt = DateTime.Now,
            // On garde le texte intégral en plus des morceaux : c'est la seule façon de
            // pouvoir modifier le document plus tard (les morceaux se chevauchent, donc
            // les recoller ne redonnerait pas l'original).
            Content = text,
        };

        // L'insertion remplit document.Id (clé auto-incrémentée), dont les morceaux ont
        // besoin pour pointer vers leur document.
        await ChatDatabase.Shared.SaveDocumentAsync(document);

        await SaveChunkRowsAsync(document.Id, chunks, vectors);
        return document;
    }

    /// <summary>
    /// Remplace le texte d'un document existant : re-découpe, re-vectorise, et échange
    /// tous ses morceaux. Le document garde son <c>Id</c>, son titre et sa date d'ajout,
    /// de sorte qu'une mise à jour n'apparaisse pas comme un nouveau document.
    /// </summary>
    public async Task<KnowledgeDocument> ReplaceTextAsync(KnowledgeDocument document, string text)
    {
        var chunks = TextChunker.Split(text);

        if (chunks.Count == 0)
            throw new InvalidOperationException("Le nouveau texte ne contient rien d'exploitable.");

        // Même ordre qu'à l'ingestion (vectoriser avant d'écrire), et pour une raison
        // encore plus forte ici : l'étape suivante SUPPRIME les morceaux existants. Si
        // l'appel API échouait après cette suppression, le document deviendrait
        // introuvable alors qu'il fonctionnait très bien avant la mise à jour.
        var vectors = await embeddings.EmbedManyAsync(chunks);

        await ChatDatabase.Shared.DeleteChunksOfAsync(document.Id);
        await SaveChunkRowsAsync(document.Id, chunks, vectors);

        document.Content = text;
        document.ChunkCount = chunks.Count;
        document.UpdatedAt = DateTime.Now;
        await ChatDatabase.Shared.UpdateDocumentAsync(document);

        return document;
    }

    /// <summary>
    /// Cherche les documents qui parlent déjà du même sujet qu'un texte donné, pour éviter
    /// d'en créer un doublon. Coûte un seul appel d'embedding, quelle que soit la taille
    /// de la base : les vecteurs des documents stockés sont déjà en SQLite.
    /// </summary>
    /// <param name="ignoreDocumentId">
    /// Document à exclure de la comparaison — indispensable quand on vérifie une mise à
    /// jour, sinon le document se signale lui-même comme son propre doublon.
    /// </param>
    public async Task<List<SimilarDocument>> FindSimilarDocumentsAsync(string text, int? ignoreDocumentId = null)
    {
        // Base d'abord, comme pour la recherche : inutile de payer un embedding s'il n'y
        // a rien à quoi comparer.
        var chunks = await ChatDatabase.Shared.GetAllChunksAsync();

        if (ignoreDocumentId is int ignored)
            chunks = chunks.Where(chunk => chunk.DocumentId != ignored).ToList();

        if (chunks.Count == 0)
            return [];

        // On ne vectorise que le PREMIER morceau du texte, pas le texte entier : l'API
        // d'embeddings plafonne autour de 8 000 tokens et un document peut dépasser, ce
        // qui ferait échouer l'appel. Le début d'un texte suffit largement à reconnaître
        // qu'un document du même sujet existe déjà.
        var probe = TextChunker.Split(text).FirstOrDefault();

        if (string.IsNullOrWhiteSpace(probe))
            return [];

        var probeVector = await embeddings.EmbedAsync(probe);
        var documents = (await ChatDatabase.Shared.GetDocumentsAsync()).ToDictionary(d => d.Id);

        return chunks
            .Select(chunk => new
            {
                chunk.DocumentId,
                Score = VectorMath.CosineSimilarity(probeVector, VectorMath.FromBlob(chunk.Embedding)),
            })
            .Where(scored => scored.Score >= DuplicateSimilarity)
            .GroupBy(scored => scored.DocumentId)
            // Le score d'un document est celui de son MEILLEUR morceau, pas sa moyenne :
            // dans un document de trente pages, une moyenne diluerait le seul paragraphe
            // qui fait effectivement doublon jusqu'à le faire passer sous le seuil.
            .Where(group => documents.ContainsKey(group.Key))
            .Select(group => new SimilarDocument(documents[group.Key], group.Max(scored => scored.Score)))
            .OrderByDescending(similar => similar.Score)
            .ToList();
    }

    // Factorisé entre l'ingestion et le remplacement : dans les deux cas on associe
    // chaque morceau à son vecteur par position (l'API renvoie les résultats dans
    // l'ordre des textes envoyés) et on insère le tout en une transaction.
    private static Task SaveChunkRowsAsync(int documentId, IReadOnlyList<string> chunks, IReadOnlyList<float[]> vectors) =>
        ChatDatabase.Shared.SaveChunksAsync(chunks.Select((chunk, index) => new DocumentChunk
        {
            DocumentId = documentId,
            Ordinal = index,
            Text = chunk,
            Embedding = VectorMath.ToBlob(vectors[index]),
        }).ToList());

    /// <summary>
    /// Cherche les morceaux les plus proches de la question.
    /// </summary>
    /// <remarks>
    /// La recherche est exhaustive : on compare la question à TOUS les morceaux stockés,
    /// sans index vectoriel. C'est volontairement simple et parfaitement adapté à quelques
    /// milliers de morceaux (quelques dizaines de millisecondes). Au-delà d'environ 50 000,
    /// il faudra passer à un vrai index (extension sqlite-vec, ou pgvector côté serveur).
    /// </remarks>
    public async Task<List<SearchHit>> SearchAsync(string query, int topK = DefaultTopK)
    {
        // On lit la base d'abord : si elle est vide, on évite de payer un embedding
        // pour une recherche qui ne peut rien renvoyer.
        var chunks = await ChatDatabase.Shared.GetAllChunksAsync();

        if (chunks.Count == 0)
            return [];

        var queryVector = await embeddings.EmbedAsync(query);

        return chunks
            .Select(chunk => new SearchHit(
                chunk,
                VectorMath.CosineSimilarity(queryVector, VectorMath.FromBlob(chunk.Embedding))))
            .Where(hit => hit.Score >= MinimumSimilarity)
            .OrderByDescending(hit => hit.Score)
            .Take(topK)
            .ToList();
    }
}
