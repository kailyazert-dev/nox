using System.Text.Json;

namespace Nox.Services.Tools;

/// <summary>
/// Lecture sûre des arguments JSON qu'un outil reçoit du modèle.
/// Le modèle peut oublier un champ ou envoyer un type inattendu : plutôt que de
/// laisser <c>GetProperty</c> lever une exception, ce helper renvoie une valeur
/// vide par défaut. La validation « ce champ est-il réellement présent ? » reste
/// à la charge de chaque outil (voir <see cref="GetString"/>).
/// </summary>
public sealed class ToolArguments
{
    private readonly JsonElement root;

    public ToolArguments(string argumentsJson)
    {
        // On clone l'élément racine pour qu'il survive à la libération du document.
        using var doc = JsonDocument.Parse(argumentsJson);
        root = doc.RootElement.Clone();
    }

    /// <summary>Renvoie la chaîne du champ demandé, ou une chaîne vide s'il est absent/non-textuel.</summary>
    public string GetString(string name) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>
    /// Renvoie l'entier du champ demandé, ou <c>0</c> s'il est absent ou illisible.
    /// Zéro fait office de « non fourni » : les identifiants SQLite auto-incrémentés
    /// commencent à 1, donc aucun document valide ne porte ce numéro.
    /// </summary>
    /// <remarks>
    /// Les deux formes sont acceptées : le modèle envoie parfois un identifiant sous
    /// forme de texte (<c>"12"</c>) au lieu d'un nombre JSON (<c>12</c>), et refuser
    /// l'appel pour cette seule raison serait un aller-retour perdu.
    /// </remarks>
    public int GetInt(string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var value))
            return 0;

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out var parsed) => parsed,
            _ => 0,
        };
    }

    /// <summary>
    /// Renvoie le booléen du champ demandé, ou <paramref name="fallback"/> s'il est absent.
    /// Comme pour <see cref="GetInt"/>, la forme textuelle (<c>"true"</c>) est tolérée.
    /// </summary>
    public bool GetBool(string name, bool fallback = false)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var value))
            return fallback;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => fallback,
        };
    }
}
