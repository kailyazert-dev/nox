namespace Nox.Services.Tools;

public class ToolRegistry
{
    private readonly Dictionary<string, ITool> tools = new();

    public IReadOnlyCollection<ITool> All => tools.Values;

    public void Register(ITool tool) => tools[tool.Name] = tool;

    // Frontière de sécurité : un outil qui plante (arguments mal formés, bug interne,
    // erreur réseau non rattrapée...) ne doit jamais faire échouer tout le tour de
    // conversation. On renvoie l'erreur AU MODÈLE sous forme de texte : il peut alors
    // se corriger, réessayer, ou l'expliquer à l'utilisateur.
    public async Task<string> ExecuteAsync(string name, string argumentsJson)
    {
        if (!tools.TryGetValue(name, out var tool))
            return $"Outil inconnu : {name}";

        try
        {
            return await tool.ExecuteAsync(argumentsJson);
        }
        catch (Exception ex)
        {
            return $"L'outil « {name} » a échoué : {ex.Message}";
        }
    }
}
