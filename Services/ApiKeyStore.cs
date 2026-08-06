using System.Text.Json;
using Nox.Models;

namespace Nox.Services;

public static class ApiKeyStore
{
    const string EntriesPrefKey = "api_key_entries";
    const string ActiveKeyIdPrefKey = "active_api_key_id";

    public static List<ApiKeyEntry> GetEntries()
    {
        var json = Preferences.Default.Get(EntriesPrefKey, string.Empty);
        if (string.IsNullOrEmpty(json))
            return [];

        return JsonSerializer.Deserialize<List<ApiKeyEntry>>(json) ?? [];
    }

    static void SaveEntries(List<ApiKeyEntry> entries) =>
        Preferences.Default.Set(EntriesPrefKey, JsonSerializer.Serialize(entries));

    public static string? ActiveKeyId
    {
        get
        {
            var id = Preferences.Default.Get(ActiveKeyIdPrefKey, string.Empty);
            return string.IsNullOrEmpty(id) ? null : id;
        }
        set => Preferences.Default.Set(ActiveKeyIdPrefKey, value ?? string.Empty);
    }

    public static async Task<string?> GetActiveKeyValueAsync()
    {
        var id = ActiveKeyId;
        if (id is null)
            return null;

        return await SecureStorage.Default.GetAsync($"apikey_{id}");
    }

    public static async Task<ApiKeyEntry> AddKeyAsync(string label, string secretValue)
    {
        var entry = new ApiKeyEntry { Label = label };
        await SecureStorage.Default.SetAsync($"apikey_{entry.Id}", secretValue);

        var entries = GetEntries();
        entries.Add(entry);
        SaveEntries(entries);

        if (ActiveKeyId is null)
            ActiveKeyId = entry.Id;

        return entry;
    }

    public static void RemoveKey(ApiKeyEntry entry)
    {
        SecureStorage.Default.Remove($"apikey_{entry.Id}");

        var entries = GetEntries();
        entries.RemoveAll(e => e.Id == entry.Id);
        SaveEntries(entries);

        if (ActiveKeyId == entry.Id)
            ActiveKeyId = entries.FirstOrDefault()?.Id;
    }
}
