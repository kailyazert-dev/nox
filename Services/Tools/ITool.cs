namespace Nox.Services.Tools;

public interface ITool
{
    string Name { get; }
    string Description { get; }

    /// <summary>Schéma JSON (format "input_schema" OpenAI) décrivant les paramètres attendus.</summary>
    string ParametersSchemaJson { get; }

    Task<string> ExecuteAsync(string argumentsJson);
}
