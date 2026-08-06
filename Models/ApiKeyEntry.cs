using System.Text.Json.Serialization;

namespace Nox.Models;

public class ApiKeyEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsActive { get; set; }
}
