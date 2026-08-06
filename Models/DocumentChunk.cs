using SQLite;

namespace Nox.Models;

/// <summary>
/// Un morceau de texte issu d'un <see cref="KnowledgeDocument"/>, accompagné de son
/// embedding (le vecteur qui représente son sens).
/// </summary>
public class DocumentChunk
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    // Indexé : on filtre régulièrement par document (suppression, comptage).
    [Indexed]
    public int DocumentId { get; set; }

    /// <summary>Position du morceau dans le document d'origine (0 = premier).</summary>
    public int Ordinal { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// L'embedding stocké en binaire. SQLite ne connaît pas le type « tableau de
    /// nombres décimaux » : on sérialise les float en octets (voir VectorMath).
    /// </summary>
    public byte[] Embedding { get; set; } = [];
}
