using SQLite;

namespace Nox.Models;

/// <summary>
/// Une fiche du répertoire personnel. Sa raison d'être : pouvoir dire « écris à Marie » au lieu
/// de redonner une adresse ou un numéro à chaque envoi d'e-mail, de SMS ou de message WhatsApp.
/// </summary>
public class Contact
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    /// <summary>Nom complet — la façon principale de désigner le contact.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Surnom. C'est souvent lui qu'on emploie à l'oral (« envoie ça à Papa »), il est donc
    /// fouillé au même titre que le nom par <c>search_contacts</c> et non traité comme un
    /// simple commentaire.
    /// </summary>
    public string Nickname { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// Numéro de téléphone. À saisir au format international (+33…) : c'est ce qu'attend
    /// <c>SendWhatsAppTool</c>, qui refuse un numéro local faute de pouvoir deviner le pays.
    /// </summary>
    public string Phone { get; set; } = string.Empty;

    // --- Membres d'affichage ---
    // [Ignore] est OBLIGATOIRE ici : sans lui, sqlite-net ajoute une colonne pour chaque
    // propriété publique, et un accesseur sans set devient silencieusement non écrivable.
    // Voir Models/CLAUDE.md.

    /// <summary>Nom tel qu'affiché dans la liste, surnom compris quand il y en a un.</summary>
    [Ignore]
    public string DisplayName =>
        string.IsNullOrWhiteSpace(Nickname) ? Name : $"{Name} « {Nickname} »";

    /// <summary>
    /// Coordonnées sur une ligne. Les champs vides sont écartés plutôt qu'affichés à vide :
    /// une fiche sans e-mail montrerait sinon un séparateur orphelin.
    /// </summary>
    [Ignore]
    public string Details =>
        string.Join("   ·   ", new[] { Email, Phone }.Where(value => !string.IsNullOrWhiteSpace(value)));

    [Ignore]
    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);
}
