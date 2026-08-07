namespace Nox.Services;

/// <summary>
/// Mise au format international des numéros de téléphone saisis.
/// </summary>
/// <remarks>
/// Pourquoi c'est nécessaire : WhatsApp n'accepte qu'un numéro international. Un « 06… » tapé
/// naturellement doit donc devenir « +336… » avant d'atteindre <c>SendWhatsAppTool</c>.
/// <para>
/// Le pays par défaut est la France, et c'est une VRAIE hypothèse, pas un détail : Nox est une
/// app personnelle mono-utilisateur. Elle n'est appliquée qu'aux formes reconnaissables comme
/// nationales ; tout ce qui est déjà international est respecté, et une forme inconnue est
/// renvoyée intacte plutôt que préfixée au hasard — mieux vaut un numéro refusé plus loin qu'un
/// message envoyé à un inconnu.
/// </para>
/// </remarks>
public static class PhoneNumber
{
    /// <summary>Indicatif appliqué aux numéros écrits en notation nationale.</summary>
    public const string DefaultCountryCode = "+33";

    /// <summary>
    /// Renvoie le numéro au format international quand la forme est reconnue, sinon le texte
    /// d'origine inchangé. Les espaces, points, tirets et parenthèses sont toujours retirés.
    /// </summary>
    /// <example>
    /// <c>06 12 34 56 78</c> → <c>+33612345678</c> ; <c>0033612345678</c> → <c>+33612345678</c> ;
    /// <c>+1 202 555 0143</c> → <c>+12025550143</c> ; <c>1234</c> → <c>1234</c> (inchangé).
    /// </example>
    public static string ToInternational(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var trimmed = raw.Trim();
        var digits = new string(trimmed.Where(char.IsDigit).ToArray());

        // Aucun chiffre : ce n'est pas un numéro, on ne touche à rien. Laisser passer la saisie
        // telle quelle permet à l'utilisateur de voir son erreur au lieu d'un champ vidé.
        if (digits.Length == 0)
            return trimmed;

        // Déjà international : on se contente de nettoyer la mise en forme. Surtout ne pas
        // ajouter d'indicatif ici, ce serait transformer un numéro étranger valide en numéro
        // inexistant.
        if (trimmed.StartsWith('+'))
            return "+" + digits;

        // 00 est l'autre écriture du « + » (préfixe de sortie international).
        if (digits.StartsWith("00"))
            return "+" + digits[2..];

        // Notation nationale française : 10 chiffres commençant par 0. Le 0 est un préfixe
        // interne au pays, il disparaît au profit de l'indicatif.
        if (digits.Length == 10 && digits.StartsWith('0'))
            return DefaultCountryCode + digits[1..];

        // Les 9 chiffres du numéro, sans le 0 de tête (« 6 12 34 56 78 »).
        if (digits.Length == 9)
            return DefaultCountryCode + digits;

        // Longueur inattendue : numéro court, numéro incomplet, faute de frappe. On renvoie la
        // saisie sans y toucher — deviner ici reviendrait à fabriquer un destinataire.
        return trimmed;
    }
}
