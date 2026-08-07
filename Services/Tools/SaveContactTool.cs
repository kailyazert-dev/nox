using Nox.Data;
using Nox.Models;

// Lève l'ambiguïté avec le Contact de MAUI (accès au carnet d'adresses de l'appareil).
using Contact = Nox.Models.Contact;

namespace Nox.Services.Tools;

/// <summary>
/// Pendant en écriture de <see cref="SearchContactsTool"/> : crée une fiche, ou complète une
/// fiche existante quand <c>contact_id</c> est fourni.
/// </summary>
public class SaveContactTool : ITool
{
    public string Name => "save_contact";

    // Comme pour save_knowledge, cette description est le seul garde-fou côté modèle. Les deux
    // phrases qui comptent : la demande explicite (sinon Nox ficherait tous les noms qui passent
    // dans la conversation) et le renvoi vers contact_id (sinon chaque ajout crée un doublon).
    public string Description =>
        "Enregistre une fiche dans le répertoire personnel de l'utilisateur. "
        + "À utiliser uniquement quand l'utilisateur demande explicitement de retenir ou de corriger les coordonnées de quelqu'un. "
        + "N'enregistre jamais de ta propre initiative, même si un numéro ou une adresse apparaît dans la conversation. "
        + "Pour COMPLÉTER ou CORRIGER une fiche existante, appelle d'abord search_contacts puis passe son contact_id : "
        + "sans lui, une seconde fiche est créée au lieu de modifier la première. "
        + "Le téléphone peut être donné tel que l'utilisateur le dit : un numéro français en notation locale (06…) "
        + "est converti au format international avant d'être enregistré. Pour un autre pays, donne l'indicatif (ex. +1…).";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "contact_id": { "type": "integer", "description": "Identifiant d'une fiche existante à modifier, obtenu via search_contacts. À omettre pour créer une nouvelle fiche." },
                "name": { "type": "string", "description": "Nom complet du contact" },
                "nickname": { "type": "string", "description": "Surnom, si l'utilisateur en emploie un" },
                "email": { "type": "string", "description": "Adresse e-mail" },
                "phone": { "type": "string", "description": "Téléphone au format international, ex. +33612345678" },
                "force": { "type": "boolean", "description": "Facultatif : à mettre à true uniquement pour créer une fiche malgré un homonyme déjà signalé, quand tu as vérifié qu'il s'agit d'une autre personne" }
            },
            "required": []
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var args = new ToolArguments(argumentsJson);

        var contactId = args.GetInt("contact_id");
        var name = args.GetString("name").Trim();
        var nickname = args.GetString("nickname").Trim();
        var email = args.GetString("email").Trim();

        // Même conversion que dans le formulaire des réglages : la description de l'outil
        // réclame déjà le format international, mais le modèle recopie souvent le « 06… »
        // dicté par l'utilisateur. Corriger ici évite une fiche inutilisable par send_whatsapp.
        var phone = PhoneNumber.ToInternational(args.GetString("phone").Trim());

        return contactId > 0
            ? await UpdateAsync(contactId, name, nickname, email, phone)
            : await CreateAsync(name, nickname, email, phone, args.GetBool("force"));
    }

    //--------------------------------------------------------------------------------
    //--------------------            Création              --------------------------
    //--------------------------------------------------------------------------------

    private static async Task<string> CreateAsync(string name, string nickname, string email, string phone, bool force)
    {
        // Pas de nom de repli : une fiche « sans nom » est introuvable dans la liste des
        // réglages comme dans search_contacts. Mieux vaut faire redemander le modèle.
        if (string.IsNullOrWhiteSpace(name))
            return "Nom manquant : demande à l'utilisateur le nom du contact, puis rappelle l'outil.";

        // Une fiche sans aucune coordonnée ne sert à rien — elle ne permettrait ni d'écrire
        // ni d'appeler. On refuse plutôt que de laisser une coquille vide dans le répertoire.
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(phone))
            return "Ni e-mail ni téléphone : demande au moins une coordonnée à l'utilisateur avant d'enregistrer la fiche.";

        // Détection d'homonyme AVANT toute écriture, et avant de déranger l'utilisateur avec
        // une popup. Sans ce garde-fou, chaque « retiens le numéro de Marie » ajoute une fiche
        // de plus : on se retrouve avec deux Marie dont aucune n'indique laquelle est à jour.
        if (!force)
        {
            var existing = await FindByNameAsync(name, nickname);

            if (existing is not null)
                return $"Enregistrement suspendu : le répertoire contient déjà « {existing.DisplayName} » "
                     + $"(contact_id {existing.Id} — e-mail : {Or(existing.Email)}, téléphone : {Or(existing.Phone)}). Rien n'a été écrit.\n"
                     + "S'il s'agit de la même personne, rappelle save_contact avec ce contact_id pour compléter sa fiche. "
                     + "S'il s'agit vraiment de quelqu'un d'autre, rappelle-le avec force à true.";
        }

        var contact = new Contact { Name = name, Nickname = nickname, Email = email, Phone = phone };

        // Confirmation obligatoire, comme pour save_knowledge : l'écriture n'a pas d'annulation,
        // seule une suppression manuelle dans Réglages → Contacts permet de revenir en arrière.
        var confirmed = await DialogService.ConfirmAsync(
            "Ajouter au répertoire",
            $"Créer la fiche suivante ?\n\n{Describe(contact)}",
            "Enregistrer", "Annuler");

        if (!confirmed)
            return "L'utilisateur a refusé l'enregistrement de cette fiche.";

        try
        {
            await ChatDatabase.Shared.SaveContactAsync(contact);
            return $"Fiche « {contact.DisplayName} » créée (contact_id {contact.Id}). Confirme-le brièvement à l'utilisateur.";
        }
        catch (Exception ex)
        {
            return $"Échec de l'enregistrement : {ex.Message}";
        }
    }

    //--------------------------------------------------------------------------------
    //--------------------          Mise à jour             --------------------------
    //--------------------------------------------------------------------------------

    private static async Task<string> UpdateAsync(int contactId, string name, string nickname, string email, string phone)
    {
        var contact = await ChatDatabase.Shared.FindContactAsync(contactId);

        // L'identifiant vient du modèle : il peut être inventé, ou viser une fiche supprimée
        // depuis. On le dit clairement plutôt que de créer une fiche à la place, ce qui
        // masquerait l'erreur derrière un faux succès.
        if (contact is null)
            return $"Aucune fiche ne porte le contact_id {contactId} (supprimée, ou identifiant erroné). "
                 + "Rappelle search_contacts pour retrouver la bonne fiche.";

        // Seuls les champs FOURNIS écrasent l'existant. C'est la règle importante de cet outil :
        // le modèle renvoie rarement la fiche entière, et prendre ses champs vides au pied de la
        // lettre effacerait l'e-mail d'un contact dont on vient juste de corriger le numéro.
        var updated = new Contact
        {
            Id = contact.Id,
            Name = Pick(name, contact.Name),
            Nickname = Pick(nickname, contact.Nickname),
            Email = Pick(email, contact.Email),
            Phone = Pick(phone, contact.Phone),
        };

        if (updated.Name == contact.Name
            && updated.Nickname == contact.Nickname
            && updated.Email == contact.Email
            && updated.Phone == contact.Phone)
        {
            return $"La fiche « {contact.DisplayName} » contient déjà ces informations, rien n'a été modifié. Dis-le à l'utilisateur.";
        }

        var confirmed = await DialogService.ConfirmAsync(
            "Modifier le répertoire",
            $"Remplacer :\n\n{Describe(contact)}\n\npar :\n\n{Describe(updated)}",
            "Enregistrer", "Annuler");

        if (!confirmed)
            return "L'utilisateur a refusé la modification de cette fiche.";

        try
        {
            await ChatDatabase.Shared.UpdateContactAsync(updated);
            return $"Fiche « {updated.DisplayName} » mise à jour. Confirme-le brièvement à l'utilisateur.";
        }
        catch (Exception ex)
        {
            return $"Échec de la modification : {ex.Message}";
        }
    }

    //--------------------------------------------------------------------------------

    /// <summary>
    /// Première fiche portant ce nom OU ce surnom, sans tenir compte de la casse.
    /// Le surnom compte autant que le nom : « Papa » enregistré deux fois est tout aussi
    /// gênant que deux fiches « Jean Dupont ».
    /// </summary>
    private static async Task<Contact?> FindByNameAsync(string name, string nickname)
    {
        var contacts = await ChatDatabase.Shared.GetContactsAsync();

        return contacts.FirstOrDefault(contact =>
            Same(contact.Name, name)
            || (!string.IsNullOrWhiteSpace(nickname) && Same(contact.Nickname, nickname)));
    }

    private static bool Same(string left, string right) =>
        !string.IsNullOrWhiteSpace(left) && left.Equals(right, StringComparison.OrdinalIgnoreCase);

    /// <summary>Renvoie la nouvelle valeur si elle est fournie, sinon conserve l'ancienne.</summary>
    private static string Pick(string provided, string current) =>
        string.IsNullOrWhiteSpace(provided) ? current : provided;

    private static string Describe(Contact contact) =>
        $"Nom : {contact.Name}\n"
        + $"Surnom : {Or(contact.Nickname)}\n"
        + $"E-mail : {Or(contact.Email)}\n"
        + $"Téléphone : {Or(contact.Phone)}";

    private static string Or(string value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;
}
