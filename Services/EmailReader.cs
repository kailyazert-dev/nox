using System.Net;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace Nox.Services;

/// <summary>Un email ramené de la boîte de réception, réduit à ce qui sert au modèle.</summary>
public sealed record EmailSummary(string From, string Subject, DateTimeOffset Date, string Body);

/// <summary>
/// Pendant en lecture de <see cref="EmailSender"/>. Se connecte en IMAP au même compte Gmail
/// (mêmes identifiants : adresse dans <c>Preferences</c>, mot de passe d'application dans
/// <c>SecureStorage</c>) et rapporte les emails correspondant à des critères de recherche.
/// </summary>
public static class EmailReader
{
    private const string ImapHost = "imap.gmail.com";
    private const int ImapPort = 993;

    // La conversation est bloquée pendant l'appel : mieux vaut échouer vite qu'attendre
    // les 2 minutes du délai par défaut de MailKit. Même raisonnement que le Timeout
    // de 10 s dans GetWeatherTool, en plus large car IMAP télécharge des données.
    private const int TimeoutMs = 30_000;

    /// <summary>
    /// Recherche dans la boîte de réception et renvoie les messages les plus récents d'abord.
    /// Tous les critères sont optionnels : sans aucun filtre, on obtient les derniers emails reçus.
    /// </summary>
    /// <param name="from">Fragment cherché dans l'expéditeur (nom affiché ou adresse).</param>
    /// <param name="query">Fragment cherché dans le sujet ou le corps.</param>
    /// <param name="count">Nombre maximum de messages à rapporter.</param>
    /// <param name="unreadOnly">Ne garder que les messages non lus.</param>
    /// <param name="sinceDays">Ne garder que les messages reçus depuis N jours (0 = pas de limite).</param>
    public static async Task<IReadOnlyList<EmailSummary>> FetchAsync(
        string? from, string? query, int count, bool unreadOnly, int sinceDays)
    {
        var address = Preferences.Default.Get(SettingsKeys.GmailAddress, string.Empty);
        var appPassword = await SecureStorage.Default.GetAsync(SettingsKeys.GmailAppPasswordSecureKey);

        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(appPassword))
            throw new InvalidOperationException("Aucun compte Gmail configuré. Renseigne-le dans Paramètres > Application.");

        using var client = new ImapClient { Timeout = TimeoutMs };
        await client.ConnectAsync(ImapHost, ImapPort, SecureSocketOptions.SslOnConnect);
        await client.AuthenticateAsync(address, appPassword);

        // ReadOnly est important : ouvrir en écriture ferait marquer comme « lus » les messages
        // qu'on consulte. Nox ne doit pas modifier l'état de la boîte juste pour répondre.
        var inbox = client.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadOnly);

        var uids = await inbox.SearchAsync(BuildSearchQuery(from, query, unreadOnly, sinceDays));

        // Les UID croissent avec l'ordre d'arrivée : les plus grands sont les plus récents.
        // On ne récupère donc le contenu que des N derniers, pas de tout ce que la recherche a trouvé.
        var newest = uids.OrderByDescending(uid => uid.Id).Take(count).ToList();

        var results = new List<EmailSummary>();

        if (newest.Count > 0)
        {
            // Deux temps volontairement séparés : on récupère d'abord les en-têtes et la
            // *structure* des messages (léger), puis uniquement la partie texte de chacun.
            // Télécharger le message entier ramènerait aussi les pièces jointes — un seul PDF
            // de 10 Mo suffirait à faire expirer le délai, pour une donnée dont on ne fait rien.
            var summaries = await inbox.FetchAsync(
                newest,
                MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.BodyStructure);

            foreach (var summary in summaries.OrderByDescending(s => s.Envelope?.Date ?? DateTimeOffset.MinValue))
            {
                results.Add(new EmailSummary(
                    From: summary.Envelope?.From?.ToString() ?? "(expéditeur inconnu)",
                    Subject: string.IsNullOrWhiteSpace(summary.Envelope?.Subject) ? "(sans sujet)" : summary.Envelope!.Subject,
                    Date: summary.Envelope?.Date ?? DateTimeOffset.MinValue,
                    Body: await ReadBodyAsync(inbox, summary)));
            }
        }

        await client.DisconnectAsync(quit: true);
        return results;
    }

    /// <summary>Traduit les critères en une requête IMAP, exécutée par le serveur.</summary>
    /// <remarks>
    /// Le filtrage se fait côté Gmail, pas chez nous : on ne télécharge jamais la boîte pour
    /// la trier ensuite. C'est ce qui rend la recherche instantanée même sur des milliers de mails.
    /// </remarks>
    private static SearchQuery BuildSearchQuery(string? from, string? query, bool unreadOnly, int sinceDays)
    {
        var search = SearchQuery.All;

        if (!string.IsNullOrWhiteSpace(from))
            search = search.And(SearchQuery.FromContains(from));

        if (!string.IsNullOrWhiteSpace(query))
            search = search.And(SearchQuery.Or(SearchQuery.SubjectContains(query), SearchQuery.BodyContains(query)));

        if (unreadOnly)
            search = search.And(SearchQuery.NotSeen);

        if (sinceDays > 0)
            search = search.And(SearchQuery.DeliveredAfter(DateTime.Today.AddDays(-sinceDays)));

        return search;
    }

    /// <summary>Récupère la partie texte d'un message, en repliant sur le HTML s'il n'y a pas de version texte.</summary>
    private static async Task<string> ReadBodyAsync(IMailFolder inbox, IMessageSummary summary)
    {
        var part = summary.TextBody ?? summary.HtmlBody;

        if (part is null)
            return string.Empty;

        var entity = await inbox.GetBodyPartAsync(summary.UniqueId, part);

        return entity is TextPart text
            ? (text.IsHtml ? HtmlToPlainText(text.Text) : text.Text).Trim()
            : string.Empty;
    }

    /// <summary>
    /// Réduit du HTML à du texte lisible : balises retirées, entités décodées, sauts de ligne conservés.
    /// </summary>
    /// <remarks>
    /// MimeKit ne fournit pas de convertisseur HTML → texte (il a l'inverse, texte → HTML).
    /// Ce nettoyage approximatif suffit largement ici : une newsletter HTML de 80 Ko envoyée
    /// telle quelle au modèle coûterait cher en tokens et le noierait sous du balisage.
    /// </remarks>
    private static string HtmlToPlainText(string html)
    {
        // Les scripts et les styles ne sont pas du contenu : on les retire avec leur contenu,
        // sinon le CSS d'une newsletter finirait dans le texte.
        var text = Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>", " ",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);

        // Les balises qui marquent une fin de bloc deviennent des sauts de ligne, pour ne pas
        // écraser la mise en forme en un seul paragraphe illisible.
        text = Regex.Replace(text, "<br\\s*/?>|</p>|</div>|</tr>|</li>|</h[1-6]>", "\n", RegexOptions.IgnoreCase);

        text = Regex.Replace(text, "<[^>]+>", string.Empty);   // toutes les autres balises disparaissent
        text = WebUtility.HtmlDecode(text);                    // &amp; &nbsp; &eacute; ... → & espace é
        text = text.Replace(' ', ' ');                    // l'espace insécable issu de &nbsp;

        // Les balises retirées laissent des lignes vides et des colonnes d'espaces : on compacte.
        var lines = text.Split('\n')
            .Select(line => Regex.Replace(line, "[ \\t]+", " ").Trim())
            .Where(line => line.Length > 0);

        return string.Join("\n", lines);
    }
}
