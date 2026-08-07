using Nox.Data;
using Nox.Models;
using Nox.Services;

// Lève l'ambiguïté avec le Contact de MAUI (accès au carnet d'adresses de l'appareil).
using Contact = Nox.Models.Contact;

namespace Nox.Views;

/// <summary>
/// Onglet « Contacts » des paramètres : consultation, ajout, modification et suppression des
/// fiches du répertoire. Le modèle accède aux mêmes données via search_contacts / save_contact.
/// </summary>
public partial class ContactsSettingsView : ContentView
{
    // La fiche ouverte dans le formulaire, ou null quand on en crée une nouvelle. C'est ce
    // qui permet au même bouton Enregistrer de faire un INSERT ou un UPDATE.
    Contact? openedContact;

    public ContactsSettingsView()
    {
        InitializeComponent();

        // Le constructeur ne peut pas être async : on lance le chargement sans l'attendre.
        // La liste apparaît une fraction de seconde après l'ouverture de l'onglet.
        _ = RefreshContactsAsync();
    }

    async Task RefreshContactsAsync()
    {
        var contacts = await ChatDatabase.Shared.GetContactsAsync();

        ContactsView.ItemsSource = contacts;

        ContactCountLabel.Text = contacts.Count switch
        {
            0 => string.Empty,
            1 => "1 contact",
            _ => $"{contacts.Count} contacts",
        };
    }

    //--------------------------------------------------------------------------------
    //--------------------     Ouverture d'une fiche     -----------------------------
    //--------------------------------------------------------------------------------

    void OnContactSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not Contact contact)
            return;

        // Désélection immédiate, pour la même raison que dans l'onglet Documents : sans elle
        // la ligne reste surlignée au retour, et surtout rouvrir LA MÊME fiche ne déclencherait
        // plus rien — la sélection n'aurait pas « changé ».
        ContactsView.SelectedItem = null;

        openedContact = contact;

        DetailTitleLabel.Text = "Modifier la fiche";
        NameEntry.Text = contact.Name;
        NicknameEntry.Text = contact.Nickname;
        EmailEntry.Text = contact.Email;
        PhoneEntry.Text = contact.Phone;

        ShowDetail(true);
    }

    void OnAddContactClicked(object? sender, EventArgs e)
    {
        openedContact = null;

        DetailTitleLabel.Text = "Nouveau contact";
        NameEntry.Text = string.Empty;
        NicknameEntry.Text = string.Empty;
        EmailEntry.Text = string.Empty;
        PhoneEntry.Text = string.Empty;

        ShowDetail(true);
        NameEntry.Focus();
    }

    // Un seul point qui bascule les deux panneaux : les laisser visibles tous les deux les
    // empilerait dans la même cellule de Grid, le formulaire se superposant à la liste.
    void ShowDetail(bool visible)
    {
        ContactDetailPanel.IsVisible = visible;
        ContactListPanel.IsVisible = !visible;
    }

    //--------------------------------------------------------------------------------
    //--------------------     Enregistrement et abandon     -------------------------
    //--------------------------------------------------------------------------------

    async void OnCancelContactClicked(object? sender, EventArgs e)
    {
        // On ne jette une saisie en cours qu'après confirmation : le bouton est juste à côté
        // d'Enregistrer, la faute de clic est facile et rien ne permet de récupérer la saisie.
        if (HasUnsavedChanges() && !await DialogService.ConfirmAsync(
                "Abandonner les modifications",
                "Les changements en cours ne seront pas enregistrés. Continuer ?",
                "Abandonner", "Continuer l'édition"))
            return;

        ShowDetail(false);
    }

    async void OnSaveContactClicked(object? sender, EventArgs e)
    {
        var name = Text(NameEntry);
        var nickname = Text(NicknameEntry);
        var email = Text(EmailEntry);

        // Converti à l'enregistrement, pas à la frappe : normaliser pendant que l'utilisateur
        // tape déplacerait le curseur à chaque caractère et rendrait le champ inutilisable.
        var phone = PhoneNumber.ToInternational(Text(PhoneEntry));

        // Le champ est réécrit avec le résultat : la conversion doit se VOIR. Sans ça,
        // l'utilisateur croit avoir enregistré « 06… » et ne comprend pas ce que Nox annonce.
        PhoneEntry.Text = phone;

        // Mêmes deux règles que dans SaveContactTool, et pour les mêmes raisons : une fiche sans
        // nom est introuvable dans la liste, une fiche sans coordonnée ne permet de joindre
        // personne. Elles sont revérifiées ici parce que la saisie manuelle ne passe pas par
        // l'outil — l'un ne protège pas l'autre.
        if (string.IsNullOrWhiteSpace(name))
        {
            await DialogService.AlertAsync("Nom manquant", "Donne un nom au contact avant d'enregistrer.");
            return;
        }

        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(phone))
        {
            await DialogService.AlertAsync(
                "Coordonnées manquantes",
                "Renseigne au moins un e-mail ou un numéro de téléphone : sans l'un des deux, Nox ne pourra joindre personne.");
            return;
        }

        // Avertissement et non refus : contrairement à l'outil, c'est l'utilisateur lui-même qui
        // saisit, il sait donc mieux que nous s'il s'agit vraiment de deux personnes distinctes.
        if (openedContact is null && await FindHomonymAsync(name, nickname) is { } existing
            && !await DialogService.ConfirmAsync(
                "Contact déjà présent",
                $"Le répertoire contient déjà « {existing.DisplayName} ».\n\n"
                + "Enregistrer créera une seconde fiche. Pour corriger l'existante, annule et touche-la dans la liste.",
                "Créer quand même", "Annuler"))
            return;

        SaveContactButton.IsEnabled = false;

        try
        {
            if (openedContact is null)
            {
                await ChatDatabase.Shared.SaveContactAsync(
                    new Contact { Name = name, Nickname = nickname, Email = email, Phone = phone });
            }
            else
            {
                openedContact.Name = name;
                openedContact.Nickname = nickname;
                openedContact.Email = email;
                openedContact.Phone = phone;
                await ChatDatabase.Shared.UpdateContactAsync(openedContact);
            }

            await RefreshContactsAsync();
            ShowDetail(false);
        }
        catch (Exception ex)
        {
            await DialogService.AlertAsync("Échec de l'enregistrement", ex.Message);
        }
        finally
        {
            // finally : le bouton doit redevenir utilisable même si l'écriture a échoué, sinon
            // la saisie resterait à l'écran sans aucune issue.
            SaveContactButton.IsEnabled = true;
        }
    }

    // En création, le moindre caractère saisi est une modification à ne pas jeter sans
    // confirmation ; en modification, on compare à l'état d'origine.
    bool HasUnsavedChanges() =>
        openedContact is null
            ? !string.IsNullOrWhiteSpace(Text(NameEntry))
              || !string.IsNullOrWhiteSpace(Text(NicknameEntry))
              || !string.IsNullOrWhiteSpace(Text(EmailEntry))
              || !string.IsNullOrWhiteSpace(Text(PhoneEntry))
            : Text(NameEntry) != openedContact.Name
              || Text(NicknameEntry) != openedContact.Nickname
              || Text(EmailEntry) != openedContact.Email
              || Text(PhoneEntry) != openedContact.Phone;

    /// <summary>Première fiche portant ce nom ou ce surnom, sans tenir compte de la casse.</summary>
    static async Task<Contact?> FindHomonymAsync(string name, string nickname)
    {
        var contacts = await ChatDatabase.Shared.GetContactsAsync();

        return contacts.FirstOrDefault(contact =>
            contact.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(nickname)
                && contact.Nickname.Equals(nickname, StringComparison.OrdinalIgnoreCase)));
    }

    static string Text(Entry entry) => (entry.Text ?? string.Empty).Trim();

    //--------------------------------------------------------------------------------
    //--------------------          Suppression             --------------------------
    //--------------------------------------------------------------------------------

    async void OnDeleteContactClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: Contact contact })
            return;

        var confirmed = await DialogService.ConfirmAsync(
            "Supprimer le contact",
            $"« {contact.DisplayName} » sera retiré du répertoire. Cette action est irréversible.",
            "Supprimer", "Annuler");

        if (!confirmed)
            return;

        await ChatDatabase.Shared.DeleteContactAsync(contact);
        await RefreshContactsAsync();
    }
}
