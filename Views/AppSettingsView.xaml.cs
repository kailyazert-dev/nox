using Nox.Data;
using Nox.Services;

namespace Nox.Views;

/// <summary>
/// Onglet « Application » : les réglages qui portent sur l'app elle-même — son apparence et ses
/// données stockées. Le compte d'envoi d'e-mails, lui, est une information sur l'utilisateur et
/// vit dans <see cref="UserSettingsView"/>.
/// </summary>
public partial class AppSettingsView : ContentView
{
    // Le Picker déclenche SelectedIndexChanged dès qu'on lui donne sa valeur initiale. Sans ce
    // drapeau, ouvrir l'onglet réenregistrerait le thème et le réappliquerait pour rien.
    bool isInitializing = true;

    public AppSettingsView()
    {
        InitializeComponent();

        ThemePicker.ItemsSource = SettingsKeys.ThemeOptions;
        ThemePicker.SelectedItem = Preferences.Default.Get(SettingsKeys.AppThemeKey, SettingsKeys.DefaultThemeOption);

        isInitializing = false;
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
