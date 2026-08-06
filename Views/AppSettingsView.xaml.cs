using Nox.Data;
using Nox.Services;

namespace Nox.Views;

public partial class AppSettingsView : ContentView
{
    bool isInitializing = true;

    public AppSettingsView()
    {
        InitializeComponent();

        ThemePicker.ItemsSource = SettingsKeys.ThemeOptions;
        ThemePicker.SelectedItem = Preferences.Default.Get(SettingsKeys.AppThemeKey, SettingsKeys.DefaultThemeOption);

        GmailAddressEntry.Text = Preferences.Default.Get(SettingsKeys.GmailAddress, string.Empty);

        isInitializing = false;
    }

    async void OnSaveGmailClicked(object? sender, EventArgs e)
    {
        var address = GmailAddressEntry.Text?.Trim() ?? string.Empty;
        Preferences.Default.Set(SettingsKeys.GmailAddress, address);

        if (!string.IsNullOrWhiteSpace(GmailAppPasswordEntry.Text))
        {
            await SecureStorage.Default.SetAsync(SettingsKeys.GmailAppPasswordSecureKey, GmailAppPasswordEntry.Text);
            GmailAppPasswordEntry.Text = string.Empty;
        }

        await DialogService.AlertAsync("Enregistré", "Le compte Gmail a été mis à jour.");
    }

    void OnThemeChanged(object? sender, EventArgs e)
    {
        if (isInitializing || ThemePicker.SelectedItem is not string theme)
            return;

        Preferences.Default.Set(SettingsKeys.AppThemeKey, theme);
        SettingsKeys.ApplyTheme(theme);
    }

    async void OnClearHistoryClicked(object? sender, EventArgs e)
    {
        var confirmed = await DialogService.ConfirmAsync(
            "Effacer l'historique",
            "Cette action supprimera définitivement toutes les conversations enregistrées. Continuer ?",
            "Effacer", "Annuler");

        if (!confirmed)
            return;

        await ChatDatabase.Shared.ClearAllDataAsync();
        AppEvents.RaiseHistoryCleared();
        await DialogService.AlertAsync("Terminé", "L'historique a été effacé.");
    }
}
