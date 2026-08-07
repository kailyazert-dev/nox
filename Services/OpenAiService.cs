#pragma warning disable OPENAI001

using System.ClientModel;
using System.Text;
using Nox.Models;
using Nox.Services.Tools;           // On importe tous les tools du dossier Services/Tools
using OpenAI;
using OpenAI.Responses;

namespace Nox.Services;

public class OpenAiService          // public sur la classe permet de la rendre visible partout dans le projet.
{
    // Nombre maximum de tours d'appels d'outils pour une seule réponse. Garde-fou
    // contre une boucle sans fin (le modèle qui rappellerait un outil indéfiniment),
    // qui bloquerait l'app et consommerait des appels API payants sans limite.
    private const int MaxToolIterations = 5;                    // private = invisible depuis l'extérieur de la classe
    private readonly ResponsesClient client;                    // readonly = affectable une seule fois, dans le constructeur, puis plus jamais.
    private readonly ToolRegistry toolRegistry = new();         // Le new() sans pamaêtre est un raccourci, le type est déjà écrit à gauche (ToolRegistry), inutile de le répéter.


    //----------------------------------------------------------------------------------------------------------------------------------------------------
    //------------------------------------------------     Le constructeur de la classe (__init__)       -------------------------------------------------
    //----------------------------------------------------------------------------------------------------------------------------------------------------
    public OpenAiService(string apiKey)                         
    {
        var openAiClient = new OpenAIClient(new ApiKeyCredential(apiKey));
        client = openAiClient.GetResponsesClient();
        
        toolRegistry.Register(new SendEmailTool());             // Tool du dossier Services/Tools
        toolRegistry.Register(new ReadEmailsTool());            // Lecture IMAP de la boîte de réception
        toolRegistry.Register(new GetWeatherTool());            // Tool du dossier Services/Tools
        toolRegistry.Register(new GetLocationTool());           // Position de l'appareil (permission demandée à l'usage)
        toolRegistry.Register(new SendSmsTool());               // Tool du dossier Services/Tools
        toolRegistry.Register(new SendWhatsAppTool());          // Ouvre WhatsApp pré-rempli : n'envoie pas lui-même
        toolRegistry.Register(new SearchContactsTool());        // Répertoire : retrouver une adresse ou un numéro par le nom
        toolRegistry.Register(new SaveContactTool());           // Répertoire en écriture : créer ou compléter une fiche
        toolRegistry.Register(new SearchKnowledgeTool(apiKey)); // RAG : celui-ci a besoin de la clé pour vectoriser la question
        toolRegistry.Register(new SaveKnowledgeTool(apiKey));   // RAG en écriture : même besoin, pour vectoriser le texte enregistré
        toolRegistry.Register(new UpdateKnowledgeTool(apiKey)); // RAG en modification : évite qu'une correction crée un doublon au lieu de corriger
    }


    //----------------------------------------------------------------------------------------------------------------------------------------------------
    //-----------------------------------     Fonction attachée à la classe qui creer le prompt systeme + le ton       -----------------------------------
    //----------------------------------------------------------------------------------------------------------------------------------------------------
    private static string BuildInstructions()                 
    {
        var systemPrompt = Preferences.Default.Get(SettingsKeys.SystemPrompt, SettingsKeys.DefaultSystemPrompt);    // systemPrompt == "SettingsKeys.SelectedModel" else "SettingsKeys.DefaultModel"
        var tone = Preferences.Default.Get(SettingsKeys.NoxTone, SettingsKeys.DefaultTone);                         // Le ton du model "chaleur/amical..."
        return $"{systemPrompt}\n{SettingsKeys.GetTonePhrase(tone)}";
    }


    //----------------------------------------------------------------------------------------------------------------------------------------------------
    //------------------------------     Traduit le nom technique d'un outil en phrase lisible pour l'UI      ---------------------------------------------
    //----------------------------------------------------------------------------------------------------------------------------------------------------
    // Un switch ici plutôt qu'une propriété "DisplayName" sur ITool : ce libellé sert uniquement
    // à l'affichage, il n'a rien à faire dans le contrat des outils. Un nouvel outil non listé
    // retombe simplement sur son nom technique, il n'y a donc rien d'obligatoire à ajouter ici.
    private static string DescribeTool(string toolName) => toolName switch
    {
        "send_email" => "Envoi d'un e-mail",
        "read_emails" => "Lecture de ta boîte mail",
        "send_sms" => "Envoi d'un SMS",
        "send_whatsapp" => "Préparation d'un message WhatsApp",
        "get_weather" => "Consultation de la météo",
        "get_location" => "Lecture de ta position",
        "search_contacts" => "Consultation de ton répertoire",
        "save_contact" => "Enregistrement dans ton répertoire",
        "search_knowledge" => "Recherche dans tes documents",
        "save_knowledge" => "Enregistrement dans tes documents",
        "update_knowledge" => "Mise à jour de tes documents",
        _ => $"Utilisation de l'outil « {toolName} »",
    };


    //----------------------------------------------------------------------------------------------------------------------------------------------------
    //------------------------------------------------        Fonction qui envoie le msg au LLM          -------------------------------------------------
    //----------------------------------------------------------------------------------------------------------------------------------------------------
    /// <param name="progress">
    /// Facultatif : reçoit l'état courant (texte reçu jusqu'ici + outils utilisés) à chaque
    /// morceau du flux, pour que l'interface l'affiche en direct. Le service ne connaît
    /// toujours pas l'UI : il ne fait que « publier » des données.
    /// </param>
    /// <param name="cancellationToken">
    /// Facultatif : permet à l'appelant d'interrompre la génération en cours (bouton « Stop »).
    /// Une annulation n'est PAS une erreur ici : la méthode renvoie normalement le texte déjà
    /// reçu, l'utilisateur garde donc sous les yeux ce qui avait commencé à s'écrire.
    /// </param>
    public async Task<AssistantReply> SendMessageAsync(
        IEnumerable<ChatMessage> history,
        IProgress<ReplyUpdate>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var toolSteps = new List<string>();     // Rempli de façon synchrone : toujours complet au retour.
        var answer = new StringBuilder();       // Le texte accumulé, tous tours d'outils confondus.

        var options = new CreateResponseOptions                                                     
        {
            Model = Preferences.Default.Get(SettingsKeys.SelectedModel, SettingsKeys.DefaultModel), // On récupère le model
            Instructions = BuildInstructions(),                                                     // Le prompt systeme
            StreamingEnabled = true,                                                                // Exigé par CreateResponseStreamingAsync : le SDK refuse l'appel sans ce drapeau
        };

        options.Tools.Add(ResponseTool.CreateWebSearchTool());                                      // Déclare la liste des outils

        foreach (var tool in toolRegistry.All)                                                      // Pour chaque outils de l'annuaire
        {
            options.Tools.Add(ResponseTool.CreateFunctionTool(                                          // On creer la fonction tool                
                functionName: tool.Name,                                                                    // Son nom
                functionParameters: BinaryData.FromString(tool.ParametersSchemaJson),                       // Les paramêtres attendues (BinaryData.FromString emballe le schéma JSON, que le SDK veut sous forme de données brutes et non de texte.)
                strictModeEnabled: false,                                                                   // En mode strict, OpenAI garantit que les arguments respectent le schéma. le modèle peut donc oublier un champ. C'est exactement la raison d'être de ToolArguments.
                functionDescription: tool.Description));                                                    // La description du tool
        }

        foreach (var message in history)                                                            // Pour chaque message de l'historique 
        {
            options.InputItems.Add(message.IsFromUser                                                   // On fait la distionction entre message utilisateur et message assitant
                ? ResponseItem.CreateUserMessageItem(message.Text)
                : ResponseItem.CreateAssistantMessageItem(message.Text));
        }


        //----------------------------------------------------------------------------------------------------------------------------------------------------
        //------------------------------------------------             La boucle agentique                   -------------------------------------------------
        //----------------------------------------------------------------------------------------------------------------------------------------------------
        // Tout le déroulé est enveloppé dans un try : une annulation (bouton « Stop ») coupe le flux
        // en levant une OperationCanceledException depuis n'importe quel await ci-dessous. On la
        // rattrape ici, une seule fois, et on sort par la sortie normale avec ce qui a déjà été reçu.
        try
        {
            for (var iteration = 0; iteration < MaxToolIterations; iteration++)
            {
                var turn = await StreamTurnAsync();                                                            // Lit le flux jusqu'au bout en publiant le texte au fil de l'eau

                if (turn.FunctionCalls.Count == 0)                                                             // Zéro demande d'outil :
                    return new AssistantReply(answer.ToString(), toolSteps);                                       // C'est la réponse finale, on la retourne avec les outils utilisés.

                foreach (var item in turn.OutputItems)                                                          // Pour chaque élément produit par le modèle
                    options.InputItems.Add(item);                                                                   // Ajoute l'appel dans la conversation (obligatoire avant d'injecter un résultat).

                foreach (var call in turn.FunctionCalls)                                                        // Pour chaque demandes d'outils dans la list
                {
                    // Un outil n'est pas interruptible (ToolRegistry avale toute exception, jeton
                    // d'annulation compris) : on vérifie donc AVANT de le lancer plutôt que pendant.
                    cancellationToken.ThrowIfCancellationRequested();

                    AddStep($"🔧 {DescribeTool(call.FunctionName)}");                                                   // Prévient l'interface avant de lancer l'outil (il peut être lent).
                    var result = await toolRegistry.ExecuteAsync(call.FunctionName, call.FunctionArguments.ToString()); // exécute le tool.
                    options.InputItems.Add(ResponseItem.CreateFunctionCallOutputItem(call.CallId, result));             // Ajoute la réponse du tool à la conversation.
                }
            }

            // Limite de tours atteinte : on demande une réponse finale sans autoriser
            // de nouvel appel d'outil, pour toujours renvoyer quelque chose d'utile.
            options.Tools.Clear();
            await StreamTurnAsync();
        }
        catch (OperationCanceledException)
        {
            // Arrêt demandé par l'utilisateur : ce n'est pas une panne, on ne relance pas
            // l'exception. La réponse partielle est retournée comme une réponse normale.
        }

        return new AssistantReply(answer.ToString(), toolSteps);


        //----------------------------------------------------------------------------------------------------------------------------------------------------
        //------------------------------------------     Fonctions locales : elles partagent answer, toolSteps et progress     ---------------------------------
        //----------------------------------------------------------------------------------------------------------------------------------------------------

        // Envoie la requête et consomme le flux jusqu'à la fin, en publiant chaque morceau de
        // texte. Renvoie ce dont la boucle a besoin ensuite : les éléments produits et les
        // demandes d'outils. Le SDK livre des éléments *complets* (StreamingResponseOutputItem-
        // DoneUpdate.Item), il n'y a donc aucun réassemblage d'arguments à faire à la main.
        async Task<(List<ResponseItem> OutputItems, List<FunctionCallResponseItem> FunctionCalls)> StreamTurnAsync()
        {
            var outputItems = new List<ResponseItem>();
            var functionCalls = new List<FunctionCallResponseItem>();
            var firstDeltaOfTurn = true;

            // Le jeton est passé à l'appel réseau lui-même : la connexion HTTP est réellement
            // coupée à l'annulation, on ne se contente pas d'ignorer la suite du flux.
            await foreach (var update in client.CreateResponseStreamingAsync(options, cancellationToken))
            {
                switch (update)
                {
                    case StreamingResponseOutputTextDeltaUpdate delta:
                        // Un tour précédent a déjà écrit du texte (un préambule avant un appel
                        // d'outil) : on le garde et on sépare par une ligne vide, plutôt que de
                        // l'effacer sous les yeux de l'utilisateur qui vient de le lire.
                        if (firstDeltaOfTurn && answer.Length > 0)
                            answer.Append("\n\n");
                        firstDeltaOfTurn = false;

                        answer.Append(delta.Delta);
                        Report();
                        break;

                    // Contrairement au mode non-streamé, la recherche web est annoncée *pendant*
                    // qu'elle a lieu — d'où un libellé au présent.
                    case StreamingResponseWebSearchCallInProgressUpdate:
                        AddStep("🌐 Recherche sur le web…");
                        break;

                    case StreamingResponseOutputItemDoneUpdate done:
                        outputItems.Add(done.Item);
                        if (done.Item is FunctionCallResponseItem call)
                            functionCalls.Add(call);
                        break;
                }
            }

            return (outputItems, functionCalls);
        }

        // Enregistre l'étape ET la publie. Les doublons consécutifs sont ignorés : le flux peut
        // annoncer plusieurs fois la même recherche web.
        void AddStep(string label)
        {
            if (toolSteps.Count > 0 && toolSteps[^1] == label)
                return;

            toolSteps.Add(label);
            Report();
        }

        void Report() => progress?.Report(new ReplyUpdate(answer.ToString(), string.Join("\n", toolSteps)));
    }
}
