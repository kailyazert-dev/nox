using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Maui.Media;
using Nox.Data;
using Nox.Models;
using Nox.Services;
using Nox.Views;

namespace Nox;

public partial class MainPage : ContentPage
{
    const string LegacyApiKeyStorageKey = "openai_api_key";

    // En dessous de cette largeur, le panneau devient un tiroir superposé (fermé par défaut,
    // fond assombri) au lieu d'un panneau permanent à côté du chat.
    const double NarrowLayoutBreakpoint = 700;

    readonly ObservableCollection<ChatMessage> messages = new();
    readonly ObservableCollection<Conversation> conversations = new();
    readonly ChatDatabase database = ChatDatabase.Shared;
    Conversation? currentConversation;
    bool isLoadingConversation;
    bool isNarrowLayout;
    bool layoutInitialized;
    CancellationTokenSource? toastCts;

    // Non nul UNIQUEMENT pendant une génération : c'est donc aussi l'indicateur « une réponse est
    // en cours ». Un clic sur Envoyer pendant ce temps déclenche l'annulation au lieu d'un envoi.
    CancellationTokenSource? generationCts;

    // --- Défilement de la zone de chat ---
    //
    // Un seul défilement automatique, et c'est volontaire : à l'envoi, la question remonte en haut de
    // l'écran (ScrollMessageToTop). Rien d'autre ne déplace la vue — pas de suivi du texte pendant le
    // streaming, pas de recadrage à la fin, pas de saut au dernier message à l'ouverture d'une
    // conversation : tout ça a été retiré à la demande. Ne pas rajouter de ScrollTo ailleurs.
    //
    // Pour que ce défilement puisse réellement atteindre le haut, la CollectionView a un footer
    // vide de la hauteur d'un écran : voir UpdateChatBottomSpacer.

    // Reconnaissance vocale (dictée) : service natif via CommunityToolkit.
    readonly ISpeechToText speechToText = SpeechToText.Default;
    CancellationTokenSource? speechCts;
    bool isListening;
    bool userWantsToListen;
    string micBaselineText = string.Empty;

    public MainPage()
    {
        InitializeComponent();
        MessagesView.ItemsSource = messages;
        ConversationsView.ItemsSource = conversations;

        SettingsKeys.ApplyTheme(Preferences.Default.Get(SettingsKeys.AppThemeKey, SettingsKeys.DefaultThemeOption));

        AppEvents.HistoryCleared += async () => await LoadConversationsAsync();

        // La hauteur du footer suit celle de la zone de chat, y compris au redimensionnement de la
        // fenêtre. On écoute la CollectionView et non la page : c'est la hauteur visible des messages
        // qui compte, la barre de saisie occupant une partie de la fenêtre.
        MessagesView.SizeChanged += (_, _) => UpdateChatBottomSpacer();

        Loaded += async (_, _) =>
        {
            await LoadConversationsAsync();
            await EnsureApiKeyExistsAsync();
        };
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);

        if (width > 0 && height > 0)
        {
            // La popup Paramètres doit toujours tenir dans la fenêtre, même réduite.
            // 540 doit rester égal au WidthRequest écrit dans MainPage.xaml : cette ligne
            // l'écrase au premier redimensionnement, un désaccord se verrait aussitôt.
            SettingsFrame.WidthRequest = Math.Min(540, width - 40);
            SettingsFrame.HeightRequest = Math.Min(560, height - 40);
        }

        var shouldBeNarrow = width > 0 && width < NarrowLayoutBreakpoint;
        if (layoutInitialized && shouldBeNarrow == isNarrowLayout)
            return;

        isNarrowLayout = shouldBeNarrow;
        layoutInitialized = true;

        if (isNarrowLayout)
        {
            // Fenêtre étroite (mobile, ou fenêtre PC réduite) : le panneau devient un tiroir fermé.
            SidebarPanel.IsVisible = false;
            SidebarScrim.IsVisible = false;
        }
        else
        {
            // Fenêtre large : le panneau redevient permanent, sans fond assombri.
            SidebarPanel.IsVisible = true;
            SidebarScrim.IsVisible = false;
        }

        UpdateChatAreaLayout();
    }

    // En mode large, le panneau pousse la zone de chat au lieu de la recouvrir : le chat
    // s'adapte pour occuper l'espace restant. En mode étroit, le panneau reste un tiroir
    // superposé (pas de place à céder), donc le chat garde toute la largeur.
    private void UpdateChatAreaLayout()
    {
        ChatArea.Margin = (!isNarrowLayout && SidebarPanel.IsVisible)
            ? new Thickness(260, 0, 0, 0)
            : new Thickness(0);
    }

    private async void ShowToast(string message)
    {
        toastCts?.Cancel();
        var cts = new CancellationTokenSource();
        toastCts = cts;

        ToastLabel.Text = message;
        ToastBorder.IsVisible = true;

        try
        {
            await Task.Delay(1500, cts.Token);
            ToastBorder.IsVisible = false;
        }
        catch (TaskCanceledException)
        {
            // Une nouvelle notification a pris le relais.
        }
    }

    private async Task LoadConversationsAsync()
    {
        var stored = await database.GetConversationsAsync();
        conversations.Clear();
        foreach (var conversation in stored)
            conversations.Add(conversation);

        if (conversations.Count == 0)
        {
            var first = await database.CreateConversationAsync("Nouvelle discussion");
            conversations.Add(first);
        }

        await SwitchToConversationAsync(conversations[0]);
    }

    private async Task SwitchToConversationAsync(Conversation conversation)
    {
        isLoadingConversation = true;
        currentConversation = conversation;
        ConversationsView.SelectedItem = conversation;

        messages.Clear();
        var history = await database.GetMessagesAsync(conversation.Id);

        foreach (var message in history)
            messages.Add(message);

        isLoadingConversation = false;
    }

    // Ne met pas la clé en cache : elle peut changer à tout moment depuis la fenêtre Paramètres.
    private async Task<string?> EnsureApiKeyExistsAsync()
    {
        var activeKey = await ApiKeyStore.GetActiveKeyValueAsync();

        if (string.IsNullOrWhiteSpace(activeKey))
        {
            // Migration : ancien emplacement de stockage utilisé avant la gestion multi-clés.
            var legacyKey = await SecureStorage.Default.GetAsync(LegacyApiKeyStorageKey);
            if (!string.IsNullOrWhiteSpace(legacyKey))
            {
                await ApiKeyStore.AddKeyAsync("Clé migrée", legacyKey);
                SecureStorage.Default.Remove(LegacyApiKeyStorageKey);
                activeKey = legacyKey;
            }
        }

        while (string.IsNullOrWhiteSpace(activeKey))
        {
            var newKey = await DisplayPromptAsync(
                "Clé API OpenAI",
                "Colle ta clé API OpenAI (elle sera stockée de manière chiffrée sur cet appareil) :",
                "Valider", "Annuler", placeholder: "sk-proj-...");

            if (newKey is null)
                return null; // utilisateur a annulé

            if (string.IsNullOrWhiteSpace(newKey))
                continue;

            await ApiKeyStore.AddKeyAsync("Clé par défaut", newKey);
            activeKey = newKey;
        }

        return activeKey;
    }

    private void OnOpenSettingsClicked(object? sender, EventArgs e)
    {
        // S'ouvre sur le premier onglet de la barre, Utilisateur.
        SettingsContent.Content = new UserSettingsView();
        SettingsOverlay.IsVisible = true;
    }

    private void OnCloseSettingsClicked(object? sender, EventArgs e)
    {
        SettingsOverlay.IsVisible = false;
        SettingsContent.Content = null;
    }

    private void OnShowModelTabClicked(object? sender, EventArgs e) => SettingsContent.Content = new ModelSettingsView();

    private void OnShowUserTabClicked(object? sender, EventArgs e) => SettingsContent.Content = new UserSettingsView();

    private void OnShowAppTabClicked(object? sender, EventArgs e) => SettingsContent.Content = new AppSettingsView();

    // Documents et Contacts n'ont plus de gestionnaire ici : ils ne sont plus des onglets, c'est
    // UserSettingsView qui les ouvre depuis sa section « Mes données ».

    private async void OnNewConversationClicked(object? sender, EventArgs e)
    {
        var conversation = await database.CreateConversationAsync("Nouvelle discussion");
        conversations.Insert(0, conversation);
        await SwitchToConversationAsync(conversation);
        CloseSidebarIfNarrow();
    }

    private async void OnConversationSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (isLoadingConversation)
            return;

        if (e.CurrentSelection.FirstOrDefault() is Conversation selected && selected.Id != currentConversation?.Id)
            await SwitchToConversationAsync(selected);

        CloseSidebarIfNarrow();
    }

    private void CloseSidebarIfNarrow()
    {
        if (!isNarrowLayout)
            return;

        SidebarPanel.IsVisible = false;
        SidebarScrim.IsVisible = false;
        UpdateChatAreaLayout();
    }

    private void OnToggleSidebarClicked(object? sender, EventArgs e)
    {
        SidebarPanel.IsVisible = !SidebarPanel.IsVisible;
        SidebarScrim.IsVisible = isNarrowLayout && SidebarPanel.IsVisible;
        UpdateChatAreaLayout();
    }

    private void OnSidebarScrimTapped(object? sender, TappedEventArgs e)
    {
        SidebarPanel.IsVisible = false;
        SidebarScrim.IsVisible = false;
        UpdateChatAreaLayout();
    }

    private async void OnCopyMessageClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: ChatMessage message })
            return;

        await Clipboard.Default.SetTextAsync(message.Text);
        ShowToast("Copié !");
    }

    private async void OnEditMessageClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: ChatMessage message } || currentConversation is null)
            return;

        var index = messages.IndexOf(message);
        if (index < 0)
            return;

        // Retire ce message et tout ce qui suit, de l'écran et de la base :
        // le contexte envoyé au modèle repartira uniquement de ce qui précède.
        var toRemove = messages.Skip(index).ToList();
        foreach (var old in toRemove)
            messages.Remove(old);

        await database.DeleteMessagesFromAsync(currentConversation.Id, message.Id);

        MessageEntry.Text = message.Text;
        MessageEntry.Focus();
    }

    private async void OnDeleteConversationClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: Conversation conversation })
            return;

        var confirmed = await DialogService.ConfirmAsync(
            "Supprimer la discussion",
            $"Supprimer « {conversation.Title} » ? Cette action est irréversible.",
            "Supprimer", "Annuler");

        if (!confirmed)
            return;

        await database.DeleteConversationAsync(conversation);
        conversations.Remove(conversation);

        if (currentConversation?.Id != conversation.Id)
            return;

        if (conversations.Count > 0)
        {
            await SwitchToConversationAsync(conversations[0]);
        }
        else
        {
            var fresh = await database.CreateConversationAsync("Nouvelle discussion");
            conversations.Add(fresh);
            await SwitchToConversationAsync(fresh);
        }
    }

    // --- Dictée vocale ---

    private async void OnMicClicked(object? sender, EventArgs e)
    {
        if (isListening)
            await StopListeningAsync();
        else
            await StartSessionAsync();
    }

    // Démarre une session d'écoute (permissions + abonnements). L'écoute reste active
    // jusqu'à ce que l'utilisateur appuie sur stop : chaque arrêt automatique du moteur
    // (silence/timeout) est relancé dans OnSpeechCompleted.
    private async Task StartSessionAsync()
    {
        // Deux autorisations : celle du micro (OS) et celle propre au service de reconnaissance.
        var micStatus = await Permissions.RequestAsync<Permissions.Microphone>();
        var speechGranted = await speechToText.RequestPermissions(CancellationToken.None);

        if (micStatus != PermissionStatus.Granted || !speechGranted)
        {
            ShowToast("Permission micro refusée");
            return;
        }

        // On mémorise ce qui est déjà tapé pour y ajouter la dictée au lieu de l'écraser.
        micBaselineText = MessageEntry.Text ?? string.Empty;

        speechToText.RecognitionResultUpdated += OnSpeechUpdated;
        speechToText.RecognitionResultCompleted += OnSpeechCompleted;

        userWantsToListen = true;
        isListening = true;
        MicButton.Text = "⏹";
        ShowToast("À l'écoute…");

        await StartOnePassAsync();
    }

    // Lance une passe de reconnaissance. Le moteur natif s'arrête tout seul après un
    // silence ; tant que userWantsToListen est vrai, OnSpeechCompleted rappelle ceci.
    private async Task StartOnePassAsync()
    {
        speechCts?.Dispose();
        speechCts = new CancellationTokenSource();

        try
        {
            await speechToText.StartListenAsync(
                new SpeechToTextOptions
                {
                    Culture = CultureInfo.GetCultureInfo("fr-FR"),
                    ShouldReportPartialResults = true,
                },
                speechCts.Token);
        }
        catch (Exception ex)
        {
            CleanupSpeech();
            ShowToast($"Micro indisponible : {ex.Message}");
        }
    }

    private async Task StopListeningAsync()
    {
        userWantsToListen = false; // empêche la relance automatique
        try { await speechToText.StopListenAsync(CancellationToken.None); }
        catch { /* déjà arrêté ou erreur ignorable */ }
        CleanupSpeech();
    }

    // Réinitialise l'état d'écoute (désabonnement des événements, bouton, jetons).
    private void CleanupSpeech()
    {
        speechToText.RecognitionResultUpdated -= OnSpeechUpdated;
        speechToText.RecognitionResultCompleted -= OnSpeechCompleted;
        speechCts?.Dispose();
        speechCts = null;
        isListening = false;
        userWantsToListen = false;
        MicButton.Text = "🎤";
    }

    // Résultats en temps réel (partiels) : Android renvoie le texte cumulé, on remplace donc.
    private void OnSpeechUpdated(object? sender, SpeechToTextRecognitionResultUpdatedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
            MessageEntry.Text = Combine(micBaselineText, e.RecognitionResult));
    }

    // Fin d'une passe : on fige le texte reconnu, puis on relance l'écoute tant que
    // l'utilisateur n'a pas appuyé sur stop (permet les pauses avant/entre les phrases).
    private void OnSpeechCompleted(object? sender, SpeechToTextRecognitionResultCompletedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (e.RecognitionResult.IsSuccessful && !string.IsNullOrWhiteSpace(e.RecognitionResult.Text))
            {
                // On intègre la phrase reconnue dans la base pour que la suivante s'ajoute après.
                micBaselineText = Combine(micBaselineText, e.RecognitionResult.Text);
                MessageEntry.Text = micBaselineText;
            }

            if (userWantsToListen)
                await StartOnePassAsync();
            else
                CleanupSpeech();
        });
    }

    // Donne au footer vide la hauteur d'un écran de chat. C'est ce qui rend ScrollMessageToTop
    // capable d'amener la question tout en haut, même quand la réponse en dessous est courte :
    // ScrollTo ne défile jamais au-delà de la fin de la liste, il faut donc qu'il y ait toujours au
    // moins un écran de hauteur disponible après le dernier message.
    private void UpdateChatBottomSpacer()
    {
        if (MessagesView.Height > 0)
            ChatBottomSpacer.HeightRequest = MessagesView.Height;
    }

    // Amène un message tout en haut de la zone de chat. Le seul défilement automatique de
    // l'application : appelé uniquement à l'envoi, pour que la question se place en haut et laisse
    // toute la hauteur restante à la réponse. Ne pas l'appeler ailleurs (voir docs/ui-rendering.md).
    private void ScrollMessageToTop(ChatMessage message) =>
        MessagesView.ScrollTo(message, position: ScrollToPosition.Start, animate: true);

    private static string Combine(string baseline, string recognized) =>
        string.IsNullOrWhiteSpace(baseline) ? recognized : $"{baseline} {recognized}";

    private async void OnSendClicked(object? sender, EventArgs e)
    {
        // Une génération est en cours : le bouton affiche « ⏹ Stop », ce clic l'interrompt.
        // La touche Entrée (sender = l'Entry) est ignorée dans ce cas : arrêter une réponse doit
        // être un geste volontaire, pas le résultat d'un appui réflexe dans la zone de saisie.
        if (generationCts is not null)
        {
            if (sender is not Entry)
                generationCts.Cancel();
            return;
        }

        var text = MessageEntry.Text?.Trim();
        if (string.IsNullOrEmpty(text) || currentConversation is null)
            return;

        var apiKey = await EnsureApiKeyExistsAsync();
        if (apiKey is null)
            return;

        var conversation = currentConversation;

        var userMessage = new ChatMessage { ConversationId = conversation.Id, Text = text, IsFromUser = true };
        messages.Add(userMessage);
        await database.SaveMessageAsync(userMessage);
        MessageEntry.Text = string.Empty;

        if (conversation.Title == "Nouvelle discussion")
        {
            conversation.Title = text.Length > 40 ? text[..40] + "…" : text;
            await database.UpdateConversationAsync(conversation);
            var index = conversations.IndexOf(conversation);
            if (index >= 0)
            {
                conversations.RemoveAt(index);
                conversations.Insert(0, conversation);
            }
        }

        // Instantané de l'historique AVANT d'ajouter la bulle de réponse : celle-ci vit dans la
        // même collection, et l'envoyer au modèle reviendrait à lui transmettre un message vide.
        var history = messages.ToList();

        // Bulle de la réponse. Affichée immédiatement en état d'attente (spinner), puis remplie sur
        // place : c'est le MÊME objet du début à la fin, jamais retiré ni remplacé. Le remplacer par
        // un second ChatMessage faisait clignoter la bulle à la fin de la réponse — l'élément
        // quittait la liste et un autre y entrait, avec les animations natives que ça déclenche.
        var replyMessage = new ChatMessage
        {
            ConversationId = conversation.Id,
            IsFromUser = false,
            IsPending = true,
        };
        messages.Add(replyMessage);

        // Seul défilement automatique de l'application. Placé APRÈS l'ajout de la bulle de réponse :
        // ScrollTo ne peut pas défiler au-delà de la fin de la liste, la bulle donne donc un peu de
        // hauteur supplémentaire sous la question et l'aide à atteindre le haut de l'écran.
        ScrollMessageToTop(userMessage);

        // Le bouton reste ACTIF mais change de rôle : il sert maintenant à arrêter la génération.
        // C'est aussi ce qui empêche un second envoi, puisque le clic part désormais dans la
        // branche d'annulation en haut de cette méthode.
        generationCts = new CancellationTokenSource();
        SendButton.Text = "⏹ Stop";
        MicButton.IsEnabled = false;

        // Ce callback ne sert qu'à l'affichage en direct : le service envoie à chaque fois l'état
        // complet (tout le texte reçu, toutes les étapes), il n'y a donc rien à assembler ici.
        // Progress<T> retient le contexte du thread où il est créé (ici le thread UI), la mise à
        // jour arrive donc automatiquement sur le bon thread.
        var progress = new Progress<ReplyUpdate>(update =>
        {
            replyMessage.Text = update.Text;
            replyMessage.StatusText = update.ToolSteps;
        });

        try
        {
            var service = new OpenAiService(apiKey);
            var reply = await service.SendMessageAsync(history, progress, generationCts.Token);

            // En cas d'arrêt, le service renvoie normalement le texte partiel : on le garde tel
            // quel et on signale simplement la coupure, pour que la bulle ne se lise pas comme
            // une réponse complète. Si rien n'était encore arrivé, la bulle serait vide.
            replyMessage.Text = generationCts.IsCancellationRequested
                ? (string.IsNullOrWhiteSpace(reply.Text) ? "_(génération arrêtée)_" : reply.Text + "\n\n_(génération arrêtée)_")
                : reply.Text;
            // Les outils viennent du service, jamais du callback d'affichage : c'est la seule
            // source fiable, le callback pouvant encore être en file d'attente à cet instant.
            replyMessage.ToolSteps = string.Join("\n", reply.ToolSteps);
        }
        catch (System.ClientModel.ClientResultException ex)
        {
            var detail = ex.GetRawResponse()?.Content?.ToString() ?? ex.Message;
            replyMessage.Text = $"Erreur API : {detail}";
        }
        catch (Exception ex)
        {
            replyMessage.Text = $"Erreur : {ex.Message}";
        }
        finally
        {
            // Dans un finally : même en cas d'erreur la bulle doit sortir de l'état d'attente,
            // sinon le spinner tournerait indéfiniment. C'est ce basculement, et lui seul, qui
            // transforme la bulle d'attente en bulle de réponse.
            replyMessage.IsPending = false;
            // La liste des outils est reprise par ToolSteps dans la bulle terminée : garder aussi
            // StatusText afficherait deux fois la même chose.
            replyMessage.StatusText = string.Empty;
            generationCts.Dispose();
            generationCts = null;             // Remis à null AVANT de rendre la main : c'est lui qui rouvre l'envoi.
            SendButton.Text = "Envoyer";
            MicButton.IsEnabled = true;
        }

        await database.SaveMessageAsync(replyMessage);
    }
}
