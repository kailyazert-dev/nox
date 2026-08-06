using System.Collections.ObjectModel;
using Nox.Models;
using Nox.Services;

namespace Nox.Views;

public partial class ModelSettingsView : ContentView
{
    readonly ObservableCollection<ApiKeyEntry> apiKeys = new();

    bool isInitializing = true;

    public ModelSettingsView()
    {
        InitializeComponent();
        ApiKeysView.ItemsSource = apiKeys;

        ModelPicker.ItemsSource = SettingsKeys.ModelOptions;
        ModelPicker.SelectedItem = Preferences.Default.Get(SettingsKeys.SelectedModel, SettingsKeys.DefaultModel);

        SystemPromptEditor.Text = Preferences.Default.Get(SettingsKeys.SystemPrompt, SettingsKeys.DefaultSystemPrompt);
        RefreshKeys();

        isInitializing = false;
    }

    void OnModelChanged(object? sender, EventArgs e)
    {
        if (isInitializing || ModelPicker.SelectedItem is not string model)
            return;

        Preferences.Default.Set(SettingsKeys.SelectedModel, model);
    }

    void RefreshKeys()
    {
        apiKeys.Clear();
        var activeId = ApiKeyStore.ActiveKeyId;
        foreach (var entry in ApiKeyStore.GetEntries())
        {
            entry.IsActive = entry.Id == activeId;
            apiKeys.Add(entry);
        }
    }

    async void OnSaveSystemPromptClicked(object? sender, EventArgs e)
    {
        Preferences.Default.Set(SettingsKeys.SystemPrompt, SystemPromptEditor.Text ?? string.Empty);
        await DialogService.AlertAsync("Enregistré", "Le prompt système a été mis à jour.");
    }

    async void OnAddKeyClicked(object? sender, EventArgs e)
    {
        var label = await DialogService.PromptAsync("Nouvelle clé", "Nom de la clé (ex: Compte perso) :");
        if (string.IsNullOrWhiteSpace(label))
            return;

        var key = await DialogService.PromptAsync("Nouvelle clé", $"Colle la clé API pour « {label} » :", placeholder: "sk-proj-...");
        if (string.IsNullOrWhiteSpace(key))
            return;

        await ApiKeyStore.AddKeyAsync(label, key);
        RefreshKeys();
    }

    void OnActiveKeyChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (!e.Value)
            return;

        if (sender is RadioButton { BindingContext: ApiKeyEntry entry })
            ApiKeyStore.ActiveKeyId = entry.Id;
    }

    async void OnDeleteKeyClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: ApiKeyEntry entry })
            return;

        var confirmed = await DialogService.ConfirmAsync("Supprimer", $"Supprimer la clé « {entry.Label} » ?", "Supprimer", "Annuler");
        if (!confirmed)
            return;

        ApiKeyStore.RemoveKey(entry);
        RefreshKeys();
    }
}
