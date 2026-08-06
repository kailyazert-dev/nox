using Nox.Data;
using Nox.Models;
using Nox.Services;
using Nox.Services.Rag;

namespace Nox.Views;

/// <summary>
/// Onglet « Documents » des paramètres : import de fichiers, rédaction directe, consultation
/// et suppression des documents de la base de connaissances (RAG).
/// </summary>
public partial class KnowledgeSettingsView : ContentView
{
    // Les types acceptés doivent être déclarés par plateforme : Windows attend une
    // extension, Android un type MIME, Apple un « Uniform Type Identifier ».
    static readonly FilePickerFileType TextFileTypes = new(
        new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.WinUI] = [".txt", ".md"],
            [DevicePlatform.Android] = ["text/plain", "text/markdown"],
            [DevicePlatform.iOS] = ["public.plain-text"],
            [DevicePlatform.MacCatalyst] = ["public.plain-text"],
        });

    public KnowledgeSettingsView()
    {
        InitializeComponent();

        // Le constructeur ne peut pas être async : on lance le chargement sans l'attendre.
        // La liste apparaîtra une fraction de seconde après l'ouverture de l'onglet.
        _ = RefreshDocumentsAsync();
    }

    async Task RefreshDocumentsAsync()
    {
        var documents = await ChatDatabase.Shared.GetDocumentsAsync();

        DocumentsView.ItemsSource = documents;

        // Le compteur est utile ici : la liste défile, donc on ne voit pas d'un coup d'œil
        // combien de documents elle contient.
        DocumentCountLabel.Text = documents.Count switch
        {
            0 => string.Empty,
            1 => "1 document",
            _ => $"{documents.Count} documents",
        };
    }

    //--------------------------------------------------------------------------------
    //--------------------     Consultation d'un document     ------------------------
    //--------------------------------------------------------------------------------

    // Le document actuellement ouvert dans la vue détail. Nécessaire parce que
    // l'enregistrement se produit longtemps après le clic sur la ligne, et qu'il faut
    // alors comparer les champs saisis à l'état d'origine.
    KnowledgeDocument? openedDocument;

    // Le panneau de détail sert à deux choses : modifier un document existant, ou en rédiger
    // un nouveau. Dans le second cas openedDocument est null — il n'y a encore rien en base —
    // et ce drapeau est ce qui permet aux mêmes gestionnaires de boutons de le savoir.
    bool creatingNewDocument;

    void OnDocumentSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not KnowledgeDocument document)
            return;

        // On désélectionne immédiatement, pour deux raisons : sans ça la ligne reste
        // surlignée quand on revient à la liste, et surtout retoucher LE MÊME document
        // ne déclencherait plus rien — la sélection n'aurait pas « changé ».
        DocumentsView.SelectedItem = null;

        ShowDocumentDetail(document);
    }

    // Appelé au clic sur une ligne ET après un enregistrement : dans les deux cas il faut
    // repartir d'un affichage en lecture reflétant l'état réel du document.
    void ShowDocumentDetail(KnowledgeDocument document)
    {
        openedDocument = document;
        creatingNewDocument = false;

        DetailTitleLabel.Text = document.Title;
        DetailSummaryLabel.Text = $"{document.Summary}\nSource : {document.SourcePath}";

        // Les documents importés avant la colonne Content n'ont plus de texte intégral :
        // on l'explique, plutôt que d'afficher un cadre vide qui passerait pour un bug.
        // Les modifier reste possible, et c'est même la façon de les réparer : le texte
        // saisi devient leur contenu et les extraits sont recalculés dessus.
        DetailContentMarkdown.MarkdownText = document.CanBeUpdated
            ? document.Content
            : "*Ce document a été importé avant que Nox conserve le texte intégral.* "
              + "Son contenu n'est donc plus lisible ici, même si ses extraits restent parfaitement "
              + "utilisables pour la recherche. Utilise **✏ Modifier** pour en saisir le texte, "
              + "ou réimporte le fichier.";

        ShowEditMode(false);
        ShowDetail(true);
    }

    void OnCloseDocumentClicked(object? sender, EventArgs e) => ShowDetail(false);

    // Un seul point qui bascule les deux panneaux : les laisser visibles tous les deux
    // les empilerait dans la même cellule de Grid, le texte du document se superposant
    // à la liste.
    void ShowDetail(bool visible)
    {
        DocumentDetailPanel.IsVisible = visible;
        DocumentListPanel.IsVisible = !visible;
    }

    //--------------------------------------------------------------------------------
    //--------------------     Modification d'un document     ------------------------
    //--------------------------------------------------------------------------------

    void OnEditDocumentClicked(object? sender, EventArgs e)
    {
        if (openedDocument is null)
            return;

        // On repart du texte stocké et non de ce que montre le rendu Markdown : c'est la
        // source qui est indexée, et le rendu n'est pas réversible.
        DetailTitleEntry.Text = openedDocument.Title;
        DetailContentEditor.Text = openedDocument.Content;

        ShowEditMode(true);
    }

    async void OnCancelEditClicked(object? sender, EventArgs e)
    {
        // On ne jette une saisie en cours qu'après confirmation : le bouton Annuler est
        // à côté du bouton Enregistrer, la faute de clic est facile et il n'existe aucun
        // moyen de récupérer le texte perdu.
        if (HasUnsavedChanges() && !await DialogService.ConfirmAsync(
                "Abandonner les modifications",
                "Les changements en cours ne seront pas enregistrés. Continuer ?",
                "Abandonner", "Continuer l'édition"))
            return;

        // Un document en cours de rédaction n'existe pas encore en base : il n'y a donc
        // aucune vue lecture vers laquelle revenir, on retourne directement à la liste.
        // Sans ce cas particulier, ShowEditMode(false) afficherait le contenu du document
        // consulté précédemment.
        if (creatingNewDocument)
        {
            creatingNewDocument = false;
            ShowDetail(false);
            return;
        }

        ShowEditMode(false);
    }

    async void OnSaveDocumentClicked(object? sender, EventArgs e)
    {
        if (openedDocument is null && !creatingNewDocument)
            return;

        var newTitle = (DetailTitleEntry.Text ?? string.Empty).Trim();
        var newContent = (DetailContentEditor.Text ?? string.Empty).Trim();

        // Un titre vide rendrait le document introuvable dans la liste, et un contenu vide
        // ne produirait aucun extrait : TextChunker.Split lèverait une exception.
        if (string.IsNullOrWhiteSpace(newTitle))
        {
            await DialogService.AlertAsync("Titre manquant", "Donne un titre au document avant d'enregistrer.");
            return;
        }

        if (string.IsNullOrWhiteSpace(newContent))
        {
            await DialogService.AlertAsync("Contenu vide", "Un document sans texte ne peut pas être enregistré ni recherché.");
            return;
        }

        // Les deux contrôles ci-dessus valent pour les deux modes, d'où la bifurcation ici et
        // pas plus haut : une création n'a rien à comparer, elle écrit directement.
        if (creatingNewDocument)
        {
            await CreateDocumentAsync(newTitle, newContent);
            return;
        }

        // Variable locale : passé la bifurcation ci-dessus, openedDocument est forcément
        // renseigné, mais le compilateur ne peut pas le déduire du test d'entrée (qui porte
        // sur les deux modes à la fois). On l'affirme une fois ici plutôt qu'à chaque ligne.
        var document = openedDocument!;

        var titleChanged = newTitle != document.Title;
        var contentChanged = newContent != document.Content;

        if (!titleChanged && !contentChanged)
        {
            ShowEditMode(false);
            return;
        }

        // Distinction qui compte : renommer un document n'a aucun effet sur la recherche
        // (le titre n'est pas vectorisé), donc un changement de titre seul est un simple
        // UPDATE — gratuit, instantané, et possible même sans clé API. Seul un changement
        // de contenu impose de re-découper et de re-vectoriser.
        string? apiKey = null;

        if (contentChanged)
        {
            apiKey = await ApiKeyStore.GetActiveKeyValueAsync();

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                await DialogService.AlertAsync(
                    "Clé API manquante",
                    "Modifier le texte d'un document impose de le réanalyser : ajoute une clé OpenAI dans Réglages → Modèle. "
                    + "Le titre seul, lui, peut être changé sans clé.");
                return;
            }
        }

        SaveDocumentButton.IsEnabled = false;
        SaveDocumentButton.Text = contentChanged ? "Réanalyse…" : "Enregistrement…";

        try
        {
            document.Title = newTitle;

            if (contentChanged)
            {
                // ReplaceTextAsync termine par un UpdateDocumentAsync qui écrit toute la
                // ligne : le nouveau titre, posé juste au-dessus, part avec — inutile de
                // faire une seconde écriture pour lui.
                await new KnowledgeBase(apiKey!).ReplaceTextAsync(document, newContent);
            }
            else
            {
                document.UpdatedAt = DateTime.Now;
                await ChatDatabase.Shared.UpdateDocumentAsync(document);
            }

            await RefreshDocumentsAsync();

            // On réaffiche en lecture : le rendu Markdown et le résumé (« modifié le… »)
            // reflètent alors ce qui vient réellement d'être écrit en base.
            ShowDocumentDetail(document);
        }
        catch (Exception ex)
        {
            await DialogService.AlertAsync("Échec de l'enregistrement", ex.Message);
        }
        finally
        {
            // finally : le bouton doit redevenir utilisable même si l'écriture a échoué,
            // sinon la saisie en cours serait bloquée à l'écran sans issue.
            SaveDocumentButton.IsEnabled = true;
            SaveDocumentButton.Text = "💾 Enregistrer";
        }
    }

    // En création il n'y a pas d'état d'origine auquel se comparer : le moindre caractère
    // saisi est une modification à ne pas jeter sans confirmation.
    bool HasUnsavedChanges() =>
        creatingNewDocument
            ? !string.IsNullOrWhiteSpace(DetailTitleEntry.Text)
              || !string.IsNullOrWhiteSpace(DetailContentEditor.Text)
            : openedDocument is not null
              && ((DetailTitleEntry.Text ?? string.Empty).Trim() != openedDocument.Title
                  || (DetailContentEditor.Text ?? string.Empty).Trim() != openedDocument.Content);

    // Chaque zone existe en double (Label/Entry pour le titre, MarkdownView/Editor pour le
    // contenu) : un contrôle ne peut pas à la fois rendre du Markdown et être modifiable.
    void ShowEditMode(bool editing)
    {
        DetailTitleLabel.IsVisible = !editing;
        DetailSummaryLabel.IsVisible = !editing;
        DetailReadScroll.IsVisible = !editing;
        BackToListButton.IsVisible = !editing;
        EditDocumentButton.IsVisible = !editing;

        DetailTitleEntry.IsVisible = editing;
        DetailContentEditor.IsVisible = editing;
        CancelEditButton.IsVisible = editing;
        SaveDocumentButton.IsVisible = editing;
    }

    //--------------------------------------------------------------------------------
    //--------------------     Rédaction d'un nouveau document     -------------------
    //--------------------------------------------------------------------------------

    /// <summary>
    /// Ouvre le panneau de détail vide, en mode édition : la saisie d'un document rédigé à
    /// la main et la correction d'un document existant sont exactement le même écran.
    /// </summary>
    async void OnComposeDocumentClicked(object? sender, EventArgs e)
    {
        // Vérifié dès l'ouverture et pas seulement à l'enregistrement : découvrir qu'il
        // manque une clé après avoir tapé trois pages serait inutilement frustrant.
        if (string.IsNullOrWhiteSpace(await ApiKeyStore.GetActiveKeyValueAsync()))
        {
            await DialogService.AlertAsync(
                "Clé API manquante",
                "Ajoute d'abord une clé OpenAI dans Réglages → Modèle : l'analyse d'un document nécessite l'API d'embeddings.");
            return;
        }

        creatingNewDocument = true;
        openedDocument = null;

        DetailTitleEntry.Text = string.Empty;
        DetailContentEditor.Text = string.Empty;

        ShowEditMode(true);
        ShowDetail(true);

        DetailTitleEntry.Focus();
    }

    /// <summary>Crée un document à partir du texte saisi, puis l'affiche en lecture.</summary>
    async Task CreateDocumentAsync(string title, string content)
    {
        var apiKey = await ApiKeyStore.GetActiveKeyValueAsync();

        // Revérifié ici : la clé a pu être supprimée dans l'onglet Modèle entre l'ouverture
        // de l'éditeur et l'enregistrement, les réglages étant lus à chaud partout ailleurs.
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            await DialogService.AlertAsync(
                "Clé API manquante",
                "Ajoute une clé OpenAI dans Réglages → Modèle : enregistrer un document impose de l'analyser. "
                + "Ton texte reste à l'écran en attendant.");
            return;
        }

        SaveDocumentButton.IsEnabled = false;
        SaveDocumentButton.Text = "Analyse…";

        try
        {
            var knowledgeBase = new KnowledgeBase(apiKey);

            // Même avertissement qu'à l'import : rédiger une note sur un sujet déjà couvert
            // laisserait deux documents en place, et les recherches remonteraient
            // indifféremment l'un ou l'autre.
            if (!await ConfirmDespiteDuplicatesAsync(knowledgeBase, content))
                return;

            // SourcePath n'est pas un chemin de fichier ici : c'est ce qui distingue, dans la
            // liste, un document rédigé à la main d'un fichier importé et de ce que le modèle
            // a produit lui-même (« Généré par Nox », voir SaveKnowledgeTool).
            var document = await knowledgeBase.IngestTextAsync(title, "Rédigé dans Nox", content);

            await RefreshDocumentsAsync();

            // ShowDocumentDetail retire le mode création : on passe en lecture sur le
            // document qui vient d'être créé, comme après une modification.
            ShowDocumentDetail(document);
        }
        catch (Exception ex)
        {
            await DialogService.AlertAsync("Échec de l'enregistrement", ex.Message);
        }
        finally
        {
            SaveDocumentButton.IsEnabled = true;
            SaveDocumentButton.Text = "💾 Enregistrer";
        }
    }

    //--------------------------------------------------------------------------------
    //--------------------     Import et suppression     -----------------------------
    //--------------------------------------------------------------------------------

    async void OnImportDocumentClicked(object? sender, EventArgs e)
    {
        var apiKey = await ApiKeyStore.GetActiveKeyValueAsync();

        // Sans clé active, impossible de vectoriser : on prévient au lieu de laisser
        // l'appel API échouer avec un message technique.
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            await DialogService.AlertAsync(
                "Clé API manquante",
                "Ajoute d'abord une clé OpenAI dans Réglages → Modèle : l'analyse d'un document nécessite l'API d'embeddings.");
            return;
        }

        var file = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = "Choisir un document texte",
            FileTypes = TextFileTypes,
        });

        if (file is null)      // L'utilisateur a annulé
            return;

        // L'ingestion prend plusieurs secondes : on verrouille le bouton pour éviter
        // qu'un double clic lance deux fois le même document.
        ImportDocumentButton.IsEnabled = false;
        ImportDocumentButton.Text = "Analyse en cours…";

        try
        {
            // OpenReadAsync et non File.ReadAllText : sur Android le fichier choisi est
            // une URI « content:// » que l'API fichier classique ne sait pas ouvrir.
            using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream);
            var text = await reader.ReadToEndAsync();

            var knowledgeBase = new KnowledgeBase(apiKey);

            // Même garde-fou que dans SaveKnowledgeTool, l'import manuel étant l'autre
            // façon de remplir la base : réimporter deux fois la même note (une version
            // corrigée, par exemple) laisserait les deux en place, et les recherches
            // remonteraient indifféremment l'ancienne ou la nouvelle.
            if (!await ConfirmDespiteDuplicatesAsync(knowledgeBase, text))
                return;

            var document = await knowledgeBase.IngestTextAsync(file.FileName, file.FullPath, text);

            await RefreshDocumentsAsync();
            await DialogService.AlertAsync(
                "Document ajouté",
                $"« {document.Title} » a été découpé en {document.ChunkCount} extrait(s). Nox peut maintenant le consulter.");
        }
        catch (Exception ex)
        {
            await DialogService.AlertAsync("Échec de l'ajout", ex.Message);
        }
        finally
        {
            // finally : le bouton doit redevenir utilisable même si l'ingestion a échoué.
            ImportDocumentButton.IsEnabled = true;
            ImportDocumentButton.Text = "Télécharger un document";
        }
    }

    /// <summary>
    /// Prévient si un document du même sujet est déjà en base, et renvoie <c>false</c> si
    /// l'utilisateur renonce à l'import. Ici c'est un simple avertissement, et non un refus
    /// comme côté outil : à l'import manuel c'est l'utilisateur lui-même qui a choisi le
    /// fichier, il sait donc mieux que nous s'il s'agit vraiment d'un doublon.
    /// </summary>
    static async Task<bool> ConfirmDespiteDuplicatesAsync(KnowledgeBase knowledgeBase, string text)
    {
        var similar = await knowledgeBase.FindSimilarDocumentsAsync(text);

        if (similar.Count == 0)
            return true;

        var titles = string.Join("\n", similar.Take(3).Select(match => $"• {match.Document.Title}"));

        return await DialogService.ConfirmAsync(
            "Document similaire déjà présent",
            $"La base contient déjà un contenu très proche :\n\n{titles}\n\n"
            + "Importer ce fichier créera un second document en plus de celui-ci. "
            + "Pour remplacer l'ancien, annule et supprime-le d'abord.",
            "Importer quand même", "Annuler");
    }

    async void OnDeleteDocumentClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: KnowledgeDocument document })
            return;

        var confirmed = await DialogService.ConfirmAsync(
            "Supprimer le document",
            $"« {document.Title} » et ses {document.ChunkCount} extrait(s) seront supprimés de la base. Continuer ?",
            "Supprimer", "Annuler");

        if (!confirmed)
            return;

        await ChatDatabase.Shared.DeleteDocumentAsync(document);
        await RefreshDocumentsAsync();
    }
}
