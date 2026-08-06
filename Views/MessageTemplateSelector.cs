using Nox.Models;

namespace Nox.Views;

/// <summary>
/// Choisit le gabarit de bulle selon l'expéditeur : les réponses du modèle sont
/// rendues en Markdown (MarkdownView), tandis que les messages de l'utilisateur
/// gardent un Editor en lecture seule (texte brut sélectionnable et éditable).
/// </summary>
/// <remarks>
/// Le choix ne dépend que de <c>IsFromUser</c>, qui ne change jamais — et c'est volontaire.
/// Le sélecteur n'est consulté qu'une fois, au moment où l'élément entre dans la liste : tout
/// critère susceptible d'évoluer ensuite (l'état d'attente, par exemple) obligerait à remplacer
/// la bulle par un autre ChatMessage pour que le gabarit soit rechoisi, et ce retrait-réajout
/// produit un clignotement. L'attente est donc gérée <em>à l'intérieur</em> du gabarit
/// assistant, par des liaisons sur IsPending / IsNotPending.
/// </remarks>
public class MessageTemplateSelector : DataTemplateSelector
{
    public DataTemplate UserTemplate { get; set; } = null!;
    public DataTemplate AssistantTemplate { get; set; } = null!;

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) => item switch
    {
        ChatMessage { IsFromUser: true } => UserTemplate,
        _ => AssistantTemplate,
    };
}
