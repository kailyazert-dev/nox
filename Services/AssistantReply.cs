namespace Nox.Services;

/// <summary>
/// Résultat complet d'un tour de conversation : le texte de la réponse et la liste des
/// outils qui ont servi à la produire.
/// </summary>
/// <remarks>
/// Pourquoi renvoyer les outils ici plutôt que de les collecter via l'IProgress de l'appelant :
/// Progress&lt;T&gt;.Report() ne fait que <em>mettre en file</em> son callback sur le thread UI, il ne
/// l'exécute pas immédiatement. Une étape signalée juste avant le retour de la méthode (typiquement
/// la recherche web, faite côté serveur OpenAI et connue seulement à la réception) arrivait donc
/// après que l'appelant ait déjà lu la liste — qu'il trouvait vide. Cette liste-ci est remplie de
/// façon synchrone dans la boucle : elle est toujours complète au retour.
/// </remarks>
/// <param name="Text">Le texte final destiné à l'utilisateur.</param>
/// <param name="ToolSteps">Libellés lisibles des outils utilisés, dans l'ordre. Vide si aucun.</param>
public sealed record AssistantReply(string Text, IReadOnlyList<string> ToolSteps);

/// <summary>
/// État intermédiaire pendant le streaming, envoyé à l'interface via <see cref="IProgress{T}"/>.
/// </summary>
/// <remarks>
/// Deux `string` et non la liste d'outils elle-même : cette liste est modifiée depuis le thread
/// réseau, la transmettre par référence laisserait l'interface lire une collection en cours de
/// modification. On envoie donc un instantané figé.
/// <para>
/// Chaque envoi contient le texte <em>accumulé depuis le début</em>, pas seulement le nouveau
/// morceau. L'affichage n'a donc rien à assembler et reste juste même si un envoi arrive en
/// retard ou dans le désordre — appliquer deux fois le même état ne change rien.
/// </para>
/// </remarks>
/// <param name="Text">Tout le texte reçu jusqu'ici.</param>
/// <param name="ToolSteps">Les outils utilisés jusqu'ici, un par ligne.</param>
public readonly record struct ReplyUpdate(string Text, string ToolSteps);
