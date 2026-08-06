using SQLite;

namespace Nox.Models;

/// <summary>
/// Un fichier que l'utilisateur a ajouté à la base de connaissances. Le texte y est
/// conservé deux fois, pour deux usages différents : intégral dans <see cref="Content"/>
/// (pour pouvoir le modifier), et découpé en <see cref="DocumentChunk"/> (pour la recherche).
/// </summary>
public class KnowledgeDocument
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public int ChunkCount { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.Now;

    /// <summary>
    /// Le texte intégral, tel qu'il a été ingéré. Il est indispensable pour pouvoir
    /// modifier le document plus tard : les morceaux se chevauchent de 480 caractères,
    /// on ne peut donc pas les recoller pour reconstituer l'original.
    /// </summary>
    /// <remarks>
    /// Vide pour les documents ingérés avant l'ajout de cette colonne (sqlite-net l'a
    /// créée sans valeur pour les lignes existantes). Voir <see cref="CanBeUpdated"/>.
    /// </remarks>
    public string Content { get; set; } = string.Empty;

    /// <summary>Date de la dernière modification, ou <c>null</c> si le document n'a jamais été modifié.</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>
    /// Faux pour les anciens documents dont on n'a pas gardé le texte : on ne peut rien
    /// leur ajouter, faute de savoir ce qu'ils contiennent. Les remplacer reste possible,
    /// puisque cela n'a pas besoin de l'ancien texte.
    /// </summary>
    [Ignore]
    public bool CanBeUpdated => !string.IsNullOrEmpty(Content);

    // Propriété d'affichage uniquement : [Ignore] pour que sqlite-net ne tente pas
    // de créer une colonne pour elle (même principe que ChatMessage.BubbleColor).
    // On montre la date de modification quand il y en a une : c'est celle qui répond à
    // « cette fiche est-elle à jour ? », la date d'ajout ne le fait plus dans ce cas.
    [Ignore]
    public string Summary => UpdatedAt is null
        ? $"{ChunkCount} extrait(s) — ajouté le {AddedAt:dd/MM/yyyy}"
        : $"{ChunkCount} extrait(s) — modifié le {UpdatedAt:dd/MM/yyyy}";
}
