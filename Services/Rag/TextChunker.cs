// Première étape de l'ingestion : découpe le texte brut d'un document en morceaux de
// taille bornée, en coupant de préférence sur les paragraphes. Chaque morceau reprend la
// fin du précédent (chevauchement) pour qu'une phrase à la frontière reste retrouvable.

using System.Text;

namespace Nox.Services.Rag;

/// <summary>
/// Découpe un document en morceaux de taille homogène. C'est l'étape qui détermine
/// le plus la qualité du RAG : un morceau trop gros dilue l'information (son vecteur
/// devient un « moyenne » de plusieurs sujets), un morceau trop petit perd le contexte
/// nécessaire pour être compris seul.
/// </summary>
public static class TextChunker
{
    // On compte en caractères et non en tokens, pour éviter d'embarquer un tokenizer.
    // En français, 1 token vaut environ 4 caractères : 3 200 caractères ≈ 800 tokens.
    public const int MaxCharsPerChunk = 3200;

    // Chevauchement (~15 %) : chaque morceau reprend la fin du précédent. Sans ça, une
    // phrase coupée pile à la frontière serait introuvable, car ni l'un ni l'autre des
    // deux morceaux n'en contiendrait le sens complet.
    public const int OverlapChars = 480;

    public static List<string> Split(string text)
    {
        var chunks = new List<string>();

        if (string.IsNullOrWhiteSpace(text))
            return chunks;

        // On découpe d'abord sur les paragraphes : une frontière de paragraphe est
        // presque toujours une frontière de sujet, donc un bon endroit pour couper.
        var paragraphs = text.Replace("\r\n", "\n")
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var current = new StringBuilder();

        foreach (var paragraph in paragraphs)
        {
            // Un paragraphe plus long que la limite ne rentrera jamais, même dans un
            // morceau vide : on le tranche brutalement au lieu de boucler sans fin.
            if (paragraph.Length > MaxCharsPerChunk)
            {
                Flush(chunks, current);

                foreach (var slice in SplitTooLongParagraph(paragraph))
                    chunks.Add(slice);

                continue;
            }

            // Ce paragraphe ferait déborder le morceau courant : on ferme celui-ci et on
            // ouvre le suivant en reprenant sa fin (le chevauchement).
            if (current.Length + paragraph.Length + 2 > MaxCharsPerChunk)
            {
                var closed = Flush(chunks, current);
                current.Append(TakeTail(closed, OverlapChars));
            }

            if (current.Length > 0)
                current.Append("\n\n");

            current.Append(paragraph);
        }

        Flush(chunks, current);
        return chunks;
    }

    /// <summary>
    /// Ajoute le contenu du tampon à la liste (s'il n'est pas vide), le vide, et renvoie
    /// le texte qui vient d'être fermé — utile pour en extraire le chevauchement.
    /// </summary>
    private static string Flush(List<string> chunks, StringBuilder buffer)
    {
        var text = buffer.ToString().Trim();
        buffer.Clear();

        if (text.Length > 0)
            chunks.Add(text);

        return text;
    }

    /// <summary>Renvoie les <paramref name="count"/> derniers caractères, sans couper un mot en deux.</summary>
    private static string TakeTail(string text, int count)
    {
        if (text.Length <= count)
            return text;

        var tail = text[^count..];
        var firstSpace = tail.IndexOf(' ');

        // On repart du mot suivant le premier espace : sinon le chevauchement
        // commencerait par un fragment de mot ("...ébut" au lieu de "début").
        return firstSpace >= 0 ? tail[(firstSpace + 1)..] : tail;
    }

    private static IEnumerable<string> SplitTooLongParagraph(string paragraph)
    {
        // Le pas d'avancement est plus petit que la taille du morceau : la différence
        // est exactement le chevauchement.
        const int step = MaxCharsPerChunk - OverlapChars;

        for (var start = 0; start < paragraph.Length; start += step)
        {
            var length = Math.Min(MaxCharsPerChunk, paragraph.Length - start);
            var slice = paragraph.Substring(start, length).Trim();

            if (slice.Length > 0)
                yield return slice;
        }
    }
}
