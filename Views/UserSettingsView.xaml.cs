using Nox.Services;

namespace Nox.Views;

public partial class UserSettingsView : ContentView
{
    public UserSettingsView()
    {
        InitializeComponent();

        TonePicker.ItemsSource = SettingsKeys.ToneOptions;
        DisplayNameEntry.Text = Preferences.Default.Get(SettingsKeys.DisplayName, SettingsKeys.DefaultDisplayName);
        TonePicker.SelectedItem = Preferences.Default.Get(SettingsKeys.NoxTone, SettingsKeys.DefaultTone);
    }

    async void OnSaveClicked(object? sender, EventArgs e)
    {
        var name = string.IsNullOrWhiteSpace(DisplayNameEntry.Text)
            ? SettingsKeys.DefaultDisplayName
            : DisplayNameEntry.Text.Trim();

        Preferences.Default.Set(SettingsKeys.DisplayName, name);
        AppEvents.RaiseDisplayNameChanged();

        if (TonePicker.SelectedItem is string tone)
            Preferences.Default.Set(SettingsKeys.NoxTone, tone);

        await DialogService.AlertAsync("Enregistré", "Tes préférences ont été mises à jour.");
    }
}
