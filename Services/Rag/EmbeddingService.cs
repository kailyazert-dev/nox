// Seul point de contact avec l'API d'embeddings d'OpenAI : convertit du texte en vecteurs,
// soit un texte isolé (la question posée), soit une liste groupée par lots (l'ingestion
// d'un document). Utilise un client et un modèle distincts de ceux de la conversation.

using System.ClientModel;
using OpenAI;
using OpenAI.Embeddings;

namespace Nox.Services.Rag;

/// <summary>
/// Transforme du texte en vecteurs via l'API d'embeddings d'OpenAI. C'est un service
/// distinct d'<see cref="OpenAiService"/> : les embeddings utilisent un autre client
/// du SDK (<see cref="EmbeddingClient"/>) et un autre modèle que la conversation.
/// </summary>
public class EmbeddingService
{
    /// <summary>
    /// Modèle d'embedding. Il doit rester le MÊME entre l'ingestion et la recherche :
    /// deux modèles différents produisent des vecteurs incomparables (et souvent de
    /// tailles différentes). En changer impose de réingérer tous les documents.
    /// </summary>
    public const string Model = "text-embedding-3-small";

    // L'API accepte plusieurs textes par requête. Grouper évite de payer un aller-retour
    // réseau par morceau : un document de 200 morceaux passe de 200 requêtes à 4.
    private const int BatchSize = 50;

    private readonly EmbeddingClient client;

    public EmbeddingService(string apiKey)
    {
        var openAiClient = new OpenAIClient(new ApiKeyCredential(apiKey));
        client = openAiClient.GetEmbeddingClient(Model);
    }

    /// <summary>Vectorise un seul texte (utilisé pour la question de l'utilisateur).</summary>
    public async Task<float[]> EmbedAsync(string text)
    {
        var result = await client.GenerateEmbeddingAsync(text);
        return result.Value.ToFloats().ToArray();
    }

    /// <summary>Vectorise une liste de textes (utilisé à l'ingestion d'un document).</summary>
    public async Task<List<float[]>> EmbedManyAsync(IReadOnlyList<string> texts)
    {
        var vectors = new List<float[]>(texts.Count);

        for (var start = 0; start < texts.Count; start += BatchSize)
        {
            var batch = texts.Skip(start).Take(BatchSize).ToList();
            var response = await client.GenerateEmbeddingsAsync(batch);

            // L'API garantit que les résultats reviennent dans l'ordre des textes envoyés,
            // ce qui permet de réassocier chaque vecteur à son morceau par simple position.
            vectors.AddRange(response.Value.Select(embedding => embedding.ToFloats().ToArray()));
        }

        return vectors;
    }
}
