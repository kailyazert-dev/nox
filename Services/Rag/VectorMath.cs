// Boîte à outils mathématique du RAG, sans état ni dépendance : conversion d'un vecteur
// en octets (pour le stocker en BLOB SQLite) et dans l'autre sens. Fournit aussi la
// similarité cosinus, qui sert à classer les morceaux par pertinence lors d'une recherche.

using System.Runtime.InteropServices;

namespace Nox.Services.Rag;

/// <summary>
/// Les deux seules opérations mathématiques dont le RAG a besoin : convertir un
/// vecteur pour le stocker en base, et mesurer la ressemblance entre deux vecteurs.
/// </summary>
public static class VectorMath
{
    /// <summary>
    /// Transforme un tableau de float en octets pour le stocker dans une colonne BLOB.
    /// Un float occupe 4 octets, donc 1536 dimensions = 6 144 octets par morceau.
    /// </summary>
    /// <remarks>
    /// L'ordre des octets (endianness) n'est pas normalisé ici : la base est locale à
    /// l'appareil et toutes les plateformes visées (x64, ARM64) sont little-endian, donc
    /// ce qui est écrit est toujours relu par la même architecture.
    /// </remarks>
    public static byte[] ToBlob(float[] vector) =>
        MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();

    /// <summary>Opération inverse de <see cref="ToBlob"/>.</summary>
    public static float[] FromBlob(byte[] blob) =>
        MemoryMarshal.Cast<byte, float>(blob).ToArray();

    /// <summary>
    /// Similarité cosinus : mesure l'angle entre deux vecteurs, en ignorant leur longueur.
    /// Renvoie une valeur entre -1 (sens opposé) et 1 (sens identique). C'est le cœur de
    /// la recherche : plus le score est haut, plus le morceau parle du même sujet que la
    /// question.
    /// </summary>
    public static float CosineSimilarity(float[] a, float[] b)
    {
        // Deux vecteurs de tailles différentes ne sont pas comparables : c'est le cas si
        // le modèle d'embedding a changé depuis l'ingestion. On renvoie 0 plutôt que de
        // lever une exception, pour que ces morceaux soient simplement ignorés.
        if (a.Length != b.Length || a.Length == 0)
            return 0f;

        // Accumulateurs en double : sur 1536 additions, l'imprécision du float
        // s'accumulerait suffisamment pour perturber le classement final.
        double dotProduct = 0, normA = 0, normB = 0;

        for (var i = 0; i < a.Length; i++)
        {
            dotProduct += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        if (normA == 0 || normB == 0)
            return 0f;

        return (float)(dotProduct / (Math.Sqrt(normA) * Math.Sqrt(normB)));
    }
}
