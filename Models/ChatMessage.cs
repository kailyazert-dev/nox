using System.ComponentModel;
using System.Runtime.CompilerServices;
using SQLite;

namespace Nox.Models;

/// <summary>
/// Un message de la conversation. Implémente INotifyPropertyChanged parce qu'une bulle de réponse
/// est affichée <em>avant</em> d'être remplie : le même objet passe de l'état « en attente »
/// (spinner) à la réponse définitive, en notifiant chaque étape à l'interface.
/// </summary>
public class ChatMessage : INotifyPropertyChanged
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
    public int ConversationId { get; set; }

    private string text = string.Empty;

    /// <summary>
    /// Le contenu du message. Notifie ses changements car il grossit en direct pendant le
    /// streaming de la réponse, alors que la bulle est déjà affichée.
    /// </summary>
    public string Text
    {
        get => text;
        set
        {
            if (Set(ref text, value))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasText)));
        }
    }

    /// <summary>Sert à n'afficher la zone de texte de la bulle d'attente qu'une fois le flux commencé.</summary>
    [Ignore]
    public bool HasText => !string.IsNullOrEmpty(text);

    public bool IsFromUser { get; set; }
    public DateTime SentAt { get; set; } = DateTime.Now;

    private string toolSteps = string.Empty;

    /// <summary>
    /// Outils utilisés pour produire cette réponse, un par ligne (vide s'il n'y en a eu aucun).
    /// Persisté en base : la mention reste visible quand on revient sur la conversation plus tard.
    /// Notifie ses changements car elle est renseignée alors que la bulle est déjà affichée, au
    /// moment où la réponse se termine.
    /// </summary>
    public string ToolSteps
    {
        get => toolSteps;
        set
        {
            if (Set(ref toolSteps, value))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasToolSteps)));
        }
    }

    // ---- État d'attente (spinner) : jamais persisté, d'où les [Ignore] ----

    private bool isPending;
    private string statusText = string.Empty;

    /// <summary>
    /// Vrai tant qu'on attend la réponse du modèle : la bulle affiche un spinner. La même bulle
    /// sert ensuite à la réponse définitive — elle n'est pas remplacée, c'est ce drapeau qui bascule.
    /// </summary>
    [Ignore]
    public bool IsPending
    {
        get => isPending;
        set
        {
            if (Set(ref isPending, value))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNotPending)));
        }
    }

    /// <summary>
    /// Inverse de <see cref="IsPending"/>. Existe parce qu'une liaison XAML ne sait pas inverser un
    /// booléen sans convertisseur : sert à masquer les éléments réservés à la réponse terminée
    /// (le bouton copier) pendant que le spinner tourne.
    /// </summary>
    [Ignore]
    public bool IsNotPending => !isPending;

    /// <summary>
    /// Liste des outils déjà lancés, un par ligne, affichée sous le spinner. Les étapes
    /// s'ajoutent les unes aux autres au lieu de se remplacer : un outil rapide resterait
    /// sinon à l'écran quelques millisecondes seulement, donc invisible.
    /// </summary>
    [Ignore]
    public string StatusText
    {
        get => statusText;
        set
        {
            if (Set(ref statusText, value))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasStatusText)));
        }
    }

    /// <summary>Sert à masquer le libellé quand aucun outil n'a (encore) été utilisé.</summary>
    [Ignore]
    public bool HasStatusText => !string.IsNullOrEmpty(statusText);

    /// <summary>Même rôle que HasStatusText, mais pour la mention des outils de la réponse terminée.</summary>
    [Ignore]
    public bool HasToolSteps => !string.IsNullOrEmpty(toolSteps);

    /// <summary>
    /// Côté vers lequel se rangent la bulle et ses boutons d'action : à droite pour l'utilisateur,
    /// à gauche pour le modèle. N'a d'effet visible sur la bulle que côté utilisateur — celle du
    /// modèle occupe toute la largeur, il n'y a donc rien à aligner.
    /// </summary>
    [Ignore]
    public LayoutOptions Alignment => IsFromUser ? LayoutOptions.End : LayoutOptions.Start;
    /// <summary>
    /// Fond de la bulle : bleu pour l'utilisateur, <b>transparent</b> pour le modèle — sa réponse
    /// s'affiche à même le fond du chat, sans cadre coloré.
    /// </summary>
    [Ignore]
    public Color BubbleColor => IsFromUser ? Color.FromArgb("#4A90D9") : Colors.Transparent;

    /// <summary>
    /// Couleur du texte de la bulle utilisateur uniquement : le bleu du fond ne change pas avec le
    /// thème, du blanc convient donc toujours. La bulle du modèle étant transparente, son texte doit
    /// suivre le thème et sa couleur est fixée en <c>AppThemeBinding</c> dans MainPage.xaml — une
    /// propriété C# ne saurait pas se mettre à jour lors d'un changement de thème.
    /// </summary>
    [Ignore]
    public Color TextColor => Colors.White;

    public event PropertyChangedEventHandler? PropertyChanged;

    // Petit utilitaire : n'avertit l'interface que si la valeur a réellement changé,
    // pour éviter des rafraîchissements inutiles. Renvoie true si un changement a eu lieu,
    // ce qui permet d'enchaîner sur les propriétés dérivées (HasStatusText).
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}
