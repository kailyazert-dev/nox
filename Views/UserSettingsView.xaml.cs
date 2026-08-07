using Nox.Services;

namespace Nox.Views;

/// <summary>
/// Onglet « Utilisateur » : qui est l'utilisateur (nom affiché), avec quel compte il envoie ses
/// e-mails, et l'accès à ses deux jeux de données personnelles — documents et contacts.
/// </summary>
public partial class UserSettingsView : ContentView
{
    public UserSettingsView()
    {
        InitializeComponent();

        DisplayNameEntry.Text = Preferences.Default.Get(SettingsKeys.DisplayName, SettingsKeys.DefaultDisplayName);
        GmailAddressEntry.Text = Preferences.Default.Get(SettingsKeys.GmailAddress, string.Empty);

        // Le mot de passe n'est volontairement pas rechargé : il vit dans SecureStorage, et
        // l'afficher (même masqué) n'apporterait rien qu'un risque. Champ vide = on n'y touche pas.
    }

    async void OnSaveClicked(object? sender, EventArgs e)
    {
        var name = string.IsNullOrWhiteSpace(DisplayNameEntry.Text)
            ? SettingsKeys.DefaultDisplayName
            : DisplayNameEntry.Text.Trim();

        Preferences.Default.Set(SettingsKeys.DisplayName, name);
        AppEvents.RaiseDisplayNameChanged();

        Preferences.Default.Set(SettingsKeys.GmailAddress, GmailAddressEntry.Text?.Trim() ?? string.Empty);

        // Seul un champ REMPLI remplace le mot de passe enregistré. Sans ce test, revenir dans
        // l'onglet pour corriger son nom effacerait le mot de passe au passage, et l'envoi
        // d'e-mails cesserait de fonctionner sans que rien ne l'annonce.
        if (!string.IsNullOrWhiteSpace(GmailAppPasswordEntry.Text))
        {
            await SecureStorage.Default.SetAsync(SettingsKeys.GmailAppPasswordSecureKey, GmailAppPasswordEntry.Text);
            GmailAppPasswordEntry.Text = string.Empty;
        }

        await DialogService.AlertAsync("Enregistré", "Tes informations ont été mises à jour.");
    }

    //--------------------------------------------------------------------------------
    //--------------------     Écrans hébergés (documents, contacts)     -------------
    //--------------------------------------------------------------------------------

    // Construits à la demande et non une fois pour toutes : chaque vue charge sa liste depuis la
    // base dans son constructeur, la recréer garantit un contenu à jour à chaque ouverture.

    void OnOpenDocumentsClicked(object? sender, EventArgs e) => ShowHosted(new KnowledgeSettingsView());

    void OnOpenContactsClicked(object? sender, EventArgs e) => ShowHosted(new ContactsSettingsView());

    void ShowHosted(ContentView view)
    {
        HostedContent.Content = view;
        HostedPanel.IsVisible = true;
        ProfilePanel.IsVisible = false;
    }

    void OnBackToProfileClicked(object? sender, EventArgs e)
    {
        HostedPanel.IsVisible = false;
        ProfilePanel.IsVisible = true;

        // Vidé en sortant : la vue hébergée garde sinon en mémoire toute sa liste et son état
        // d'édition, qui réapparaîtraient à la prochaine ouverture de l'onglet.
        HostedContent.Content = null;
    }
}
