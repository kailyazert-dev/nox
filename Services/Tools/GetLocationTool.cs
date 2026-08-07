namespace Nox.Services.Tools;

/// <summary>
/// Donne au modèle la position actuelle de l'utilisateur. Toute la mécanique (permission, lecture,
/// nom de la ville) vit dans <see cref="LocationService"/> : cet outil n'est qu'une porte d'entrée.
/// </summary>
public class GetLocationTool : ITool
{
    public string Name => "get_location";

    // La dernière phrase compte : sans elle, le modèle réessaie l'outil en boucle après un refus,
    // alors qu'aucun nouvel appel ne changera la réponse tant que le réglage n'a pas bougé.
    public string Description =>
        "Donne la position actuelle de l'utilisateur : ville, pays et coordonnées. "
        + "À utiliser quand il demande où il se trouve, ou quand une réponse dépend de l'endroit où il est "
        + "(ce qu'il y a à proximité, le fuseau horaire, un trajet). "
        + "Pour la météo, appelle plutôt get_weather sans ville : il s'en charge lui-même. "
        + "Si l'accès est refusé ou indisponible, dis-le simplement et demande à l'utilisateur où il est — ne réessaie pas l'outil.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {},
            "required": []
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var (location, error) = await LocationService.TryGetCurrentAsync();

        return location is null
            ? error ?? "Position indisponible."
            : $"Position actuelle de l'utilisateur : {location.Describe()}.";
    }
}
