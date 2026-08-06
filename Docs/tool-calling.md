# Le tool calling et la boucle agentique dans Nox

> Document de référence sur la façon dont Nox permet au modèle OpenAI d'agir
> (envoyer un email, chercher la météo, envoyer un SMS) au lieu de simplement répondre du texte.
>
> Fichiers concernés : `Services/OpenAiService.cs`, `Services/Tools/*.cs`, `Views/MainPage.xaml.cs`.

---

## 1. L'idée de base : un modèle ne peut rien « faire »

Un modèle de langage ne sait produire qu'une chose : **du texte**. Il n'a pas d'accès
à Internet, ni à ta boîte mail, ni à ton téléphone. Si tu lui demandes « quelle météo
à Paris ? », au mieux il invente.

Le **tool calling** (appel d'outils, aussi appelé *function calling*) est le mécanisme qui
contourne cette limite. Le principe est un contrat en trois temps :

1. **Nous** décrivons au modèle une liste d'outils disponibles : un nom, une description
   en français, et la liste des paramètres attendus.
2. Le modèle, au lieu de répondre du texte, peut répondre : *« appelle l'outil
   `get_weather` avec `{"location": "Paris"}` »*. Il ne l'exécute pas — **il le demande**.
3. **Notre code C#** exécute réellement l'outil, puis renvoie le résultat au modèle,
   qui rédige alors sa réponse finale à l'utilisateur.

Le point important à retenir : **le modèle ne touche jamais à ton système**. Il ne fait
que demander. C'est notre code qui décide d'obéir ou non — et c'est exactement là que se
placent nos garde-fous (voir §5).

## 2. La « boucle agentique », c'est quoi ?

Le point 3 ci-dessus doit pouvoir se répéter. Exemple concret :

> *« Regarde la météo à Montréal et envoie-la par email à Kyle. »*

Cela demande **deux** outils, et le second dépend du résultat du premier : le modèle doit
d'abord connaître la météo avant de pouvoir en écrire le contenu de l'email. Un seul
aller-retour ne suffit donc pas.

D'où la **boucle** : on renvoie le résultat au modèle, il redemande peut-être un autre
outil, on l'exécute, on renvoie, etc. — jusqu'à ce qu'il n'ait plus rien à demander et
produise du texte destiné à l'utilisateur.

On appelle ça « agentique » parce que le modèle décide lui-même, tour après tour, quelle
action entreprendre ensuite. Nous ne codons pas la séquence « météo puis email » : elle
émerge de ses décisions.

```
Utilisateur ──> [Nox] ──> modèle
                            │
                            ├─ demande un outil ?  ──> Nox l'exécute ──┐
                            │                                          │ (on reboucle,
                            │   <──── résultat renvoyé au modèle ───────┘  max 5 tours)
                            │
                            └─ du texte ?  ──> affiché à l'utilisateur, fin.
```

### 2.1 Le parcours complet, acteur par acteur

Ce diagramme suit un message de bout en bout, du clic sur « Envoyer » à l'affichage de la
réponse. Les acteurs correspondent aux classes réelles du projet.

```mermaid
sequenceDiagram
    autonumber
    actor U as Utilisateur
    participant MP as MainPage
    participant DB as ChatDatabase
    participant OS as OpenAiService
    participant API as API OpenAI
    participant TR as ToolRegistry
    participant T as Outil (ITool)
    participant DS as DialogService

    U->>MP: Saisit un message et clique Envoyer
    MP->>MP: EnsureApiKeyExistsAsync
    MP->>DB: SaveMessageAsync (message utilisateur)
    MP->>MP: Vide le champ, scrolle vers le bas
    MP->>MP: Ajoute la bulle d'attente (spinner)
    MP->>OS: new OpenAiService(apiKey)
    MP->>OS: SendMessageAsync(historique, progress)

    Note over OS: Préparation de la requête
    OS->>OS: Lit modèle, prompt et ton dans Preferences
    OS->>OS: Déclare l'outil web natif + les 3 outils du registre
    OS->>OS: Recopie tout l'historique dans InputItems

    loop Boucle agentique — 5 tours maximum
        OS->>API: CreateResponseStreamingAsync(options)

        loop Pour chaque morceau du flux
            API-->>OS: delta de texte / événement
            OS-->>MP: progress.Report(texte accumulé)
            MP->>MP: Met à jour la bulle (Markdown, max 1 rendu/100 ms)
        end

        alt Le modèle demande un ou plusieurs outils
            OS->>OS: Ajoute les OutputItems à InputItems
            Note right of OS: Obligatoire avant d'injecter un résultat,<br/>sinon l'API rejette la requête

            loop Pour chaque appel demandé
                OS->>OS: AddStep — enregistre l'outil
                OS-->>MP: progress.Report(étapes)
                MP->>MP: Met à jour le texte de la bulle d'attente
                OS->>TR: ExecuteAsync(nom, argumentsJson)

                alt Outil inconnu
                    TR-->>OS: "Outil inconnu ..."
                else Outil trouvé
                    TR->>T: ExecuteAsync(argumentsJson)
                    T->>T: ToolArguments lit les champs sans planter

                    alt Action irréversible — email ou SMS
                        T->>DS: ConfirmAsync
                        DS->>U: Popup de confirmation
                        U-->>DS: Envoyer ou Annuler
                        DS-->>T: true ou false
                    end

                    T-->>TR: Résultat texte, succès ou échec
                    Note right of TR: try/catch — une exception devient<br/>un texte destiné au modèle
                    TR-->>OS: Résultat texte
                end

                OS->>OS: InputItems += FunctionCallOutputItem(CallId, résultat)
            end
        else Le modèle renvoie du texte
            OS-->>MP: Réponse finale, sortie de boucle
        end
    end

    Note over OS,API: Si les 5 tours sont épuisés — filet de sécurité
    OS->>OS: options.Tools.Clear()
    OS->>API: Dernière requête, sans aucun outil
    API-->>OS: Texte garanti
    OS-->>MP: Réponse finale

    MP->>DB: SaveMessageAsync (réponse du modèle)
    MP->>U: Affiche la bulle rendue en Markdown
```

À noter sur ce schéma :

- **L'utilisateur apparaît deux fois** : au début, et au milieu de la boucle pour la
  confirmation d'envoi. C'est le seul moment où la boucle attend un humain.
- **La recherche web n'y figure pas** : elle est exécutée par les serveurs d'OpenAI, entre le
  `CreateResponseAsync` et sa réponse. Nox n'en voit jamais l'exécution.
- **Rien n'est sauvegardé en base pendant la boucle** : seuls le message utilisateur (avant)
  et la réponse finale (après) sont persistés. Voir §8.

### 2.2 La logique de décision

Même mécanisme, vu du point de vue du code : à chaque tour, une seule question compte —
*« le modèle a-t-il demandé un outil ? »*

```mermaid
flowchart TD
    A["SendMessageAsync — historique + outils déclarés"] --> B["iteration = 0"]
    B --> C{"iteration < 5 ?"}

    C -- non --> S1["options.Tools.Clear()"]
    S1 --> S2["Une dernière requête, sans outil"]
    S2 --> Z(["AssistantReply — texte + outils utilisés<br/>renvoyé à MainPage"])

    C -- oui --> D["StreamTurnAsync —<br/>lit le flux, publie le texte"]
    D --> W{"WebSearchCallInProgress<br/>dans le flux ?"}
    W -- oui --> W1["AddStep — Recherche sur le web"]
    W -- non --> E{"FunctionCallResponseItem<br/>parmi les items reçus ?"}
    W1 --> E

    E -- "aucun" --> Z

    E -- "un ou plusieurs" --> F["InputItems += OutputItems<br/>(les demandes du modèle)"]
    F --> G["AddStep, puis<br/>ToolRegistry.ExecuteAsync<br/>pour chaque appel"]

    G --> H{"L'outil existe ?"}
    H -- non --> I["Texte — Outil inconnu"]
    H -- oui --> J{"Il lève une exception ?"}
    J -- oui --> K["Texte — L'outil a échoué"]
    J -- non --> L["Texte — résultat métier"]

    I --> M["InputItems += FunctionCallOutputItem<br/>apparié par CallId"]
    K --> M
    L --> M

    M --> N["iteration++"]
    N --> C
```

Le point à retenir : **les trois issues d'un outil — inconnu, en échec, réussi — suivent
exactement le même chemin**. Toutes produisent un texte réinjecté dans la conversation.
C'est ce qui rend la boucle impossible à faire planter par un outil défectueux.

## 3. Les pièces du puzzle

Quatre fichiers, quatre responsabilités distinctes.

| Fichier | Rôle |
|---|---|
| `Services/Tools/ITool.cs` | Le **contrat**. Tout outil expose un nom, une description, un schéma de paramètres et une méthode `ExecuteAsync`. |
| `Services/Tools/ToolRegistry.cs` | L'**annuaire**. Associe un nom (`"send_email"`) à l'objet outil, et sert de frontière d'erreur. |
| `Services/Tools/ToolArguments.cs` | Le **lecteur d'arguments** sûr. Décode le JSON envoyé par le modèle sans jamais lever d'exception. |
| `Services/OpenAiService.cs` | Le **chef d'orchestre**. Déclare les outils à l'API et fait tourner la boucle. |

### 3.1 Le contrat : `ITool`

```csharp
public interface ITool
{
    string Name { get; }                  // identifiant technique, ex. "get_weather"
    string Description { get; }            // phrase en français lue par le MODÈLE
    string ParametersSchemaJson { get; }   // schéma JSON des paramètres attendus
    Task<string> ExecuteAsync(string argumentsJson);
}
```

Deux subtilités qui ne sautent pas aux yeux :

- **`Description` est un prompt, pas un commentaire.** C'est le seul indice dont le modèle
  dispose pour décider s'il doit appeler cet outil. Une description floue = un outil mal
  utilisé. C'est pourquoi `SendEmailTool.Description` contient une *consigne* :
  *« Le destinataire doit toujours être précisé explicitement par l'utilisateur »*.
- **`ExecuteAsync` renvoie toujours un `string`**, y compris en cas d'échec. Ce texte est
  destiné au modèle, pas à l'humain. `"Ville introuvable : Pariss."` est une réponse
  parfaitement valide : le modèle la lit et peut demander une correction à l'utilisateur.

### 3.2 Les trois outils existants

| Outil | Nom exposé | Ce qu'il fait | Particularité |
|---|---|---|---|
| `GetWeatherTool` | `get_weather` | Deux appels à l'API Open-Meteo : géocodage de la ville, puis relevé actuel. Traduit le code météo numérique en français. | `HttpClient` avec `Timeout` de 10 s au lieu des 100 s par défaut, sinon la conversation gèlerait. |
| `SendEmailTool` | `send_email` | Passe par `EmailSender`. | **Demande confirmation à l'utilisateur** avant l'envoi via `DialogService`. |
| `SendSmsTool` | `send_sms` | `SmsManager` d'Android. | Compilé conditionnellement (`#if ANDROID`). Sur desktop, il renvoie poliment au modèle que ce n'est pas disponible. Demande confirmation **et** la permission Android. |

Il existe un **quatrième** outil, mais d'une nature différente : la recherche web
(`ResponseTool.CreateWebSearchTool()`). Celui-là est **natif OpenAI** — il est exécuté sur
les serveurs d'OpenAI, pas chez nous. Il ne passe donc pas par `ToolRegistry` et
n'apparaît jamais comme un `FunctionCallResponseItem` dans notre boucle.

## 4. La boucle, ligne par ligne

Tout est dans `OpenAiService.SendMessageAsync` (`Services/OpenAiService.cs:71`).

### Étape A — préparer la requête

```csharp
var options = new CreateResponseOptions
{
    Model = Preferences.Default.Get(SettingsKeys.SelectedModel, SettingsKeys.DefaultModel),
    Instructions = BuildInstructions(),   // prompt système + phrase de ton
};
```

Le modèle et le prompt sont lus **à chaque appel**, jamais mis en cache. C'est volontaire :
le popup Réglages peut changer le modèle ou la clé à tout instant, et il n'y a aucun
événement de cycle de vie qui déclencherait un rafraîchissement (voir `CLAUDE.md`).

### Étape B — déclarer les outils

```csharp
options.Tools.Add(ResponseTool.CreateWebSearchTool());

foreach (var tool in toolRegistry.All)
{
    options.Tools.Add(ResponseTool.CreateFunctionTool(
        functionName:        tool.Name,
        functionParameters:  BinaryData.FromString(tool.ParametersSchemaJson),
        strictModeEnabled:   false,
        functionDescription: tool.Description));
}
```

C'est ici que l'annuaire (`ToolRegistry`) devient une liste envoyée à OpenAI. Noter
`strictModeEnabled: false` : le modèle **peut** envoyer des arguments qui ne respectent pas
exactement le schéma. C'est précisément la raison d'être de `ToolArguments` (§5.3).

### Étape C — l'historique de la conversation

```csharp
foreach (var message in history)
{
    options.InputItems.Add(message.IsFromUser
        ? ResponseItem.CreateUserMessageItem(message.Text)
        : ResponseItem.CreateAssistantMessageItem(message.Text));
}
```

`InputItems` est la mémoire de la conversation. Le modèle est **sans mémoire** entre deux
requêtes HTTP : on lui renvoie tout l'historique à chaque fois.

### Étape D — la boucle

```csharp
for (var iteration = 0; iteration < MaxToolIterations; iteration++)
{
    // Lit le flux jusqu'au bout ; le texte est publié au fil de l'eau (étape F).
    var turn = await StreamTurnAsync();

    // 1. Aucun appel d'outil demandé → c'est la réponse finale. On sort.
    if (turn.FunctionCalls.Count == 0)
        return new AssistantReply(answer.ToString(), toolSteps);

    // 2. On ajoute la sortie du modèle à l'historique (y compris ses demandes d'outils).
    foreach (var item in turn.OutputItems)
        options.InputItems.Add(item);

    // 3. On exécute chaque outil et on injecte son résultat, apparié par CallId.
    foreach (var call in functionCalls)
    {
        var result = await toolRegistry.ExecuteAsync(
            call.FunctionName, call.FunctionArguments.ToString());
        options.InputItems.Add(
            ResponseItem.CreateFunctionCallOutputItem(call.CallId, result));
    }
}
```

Trois détails qui méritent l'attention :

- **Le tri des appels de fonction** se fait dans `StreamTurnAsync` : une réponse contient
  plusieurs types d'items (texte, raisonnement, appels d'outils). On ne garde que les
  `FunctionCallResponseItem`.
- **L'étape 2 est indispensable.** Si on ajoutait le résultat d'un outil sans avoir d'abord
  ajouté la *demande* du modèle, l'API rejetterait la requête : un `function_call_output`
  orphelin, sans son `function_call` correspondant, est invalide.
- **`call.CallId`** est l'identifiant qui apparie une demande et son résultat. C'est ce qui
  permet au modèle de savoir quel résultat correspond à quel appel, quand il en a demandé
  plusieurs d'un coup (ex. la météo de trois villes en parallèle).

Comme `options.InputItems` grossit à chaque tour, la requête suivante contient tout
l'historique **plus** la trace des outils déjà appelés. Le modèle voit donc ce qu'il a déjà
fait — c'est ce qui lui permet d'enchaîner « météo → email » sans qu'on l'ait programmé.

### Étape E — la sortie de secours

```csharp
options.Tools.Clear();
await StreamTurnAsync();
return new AssistantReply(answer.ToString(), toolSteps);
```

Si la boucle épuise ses 5 tours en demandant toujours des outils, on la coupe : on **retire
tous les outils** et on refait une dernière requête. Sans outil disponible, le modèle *doit*
produire du texte. L'utilisateur obtient donc toujours une réponse, jamais un écran vide.

Coût maximal d'un envoi : 5 requêtes dans la boucle + 1 finale = **6 appels API**.

### Étape F — le streaming et le retour vers l'interface

Les requêtes passent par **`CreateResponseStreamingAsync`**, qui renvoie un
`AsyncCollectionResult<StreamingResponseUpdate>` parcouru avec `await foreach`. La fonction locale
`StreamTurnAsync` consomme un tour complet et ne retient que trois sortes d'événements :

| Événement du flux | Ce qu'on en fait |
|---|---|
| `StreamingResponseOutputTextDeltaUpdate` | `.Delta` est ajouté au `StringBuilder`, puis publié |
| `StreamingResponseWebSearchCallInProgressUpdate` | `AddStep("🌐 Recherche sur le web…")` |
| `StreamingResponseOutputItemDoneUpdate` | `.Item` est un `ResponseItem` **complet** — collecté, et retenu comme appel d'outil si c'est un `FunctionCallResponseItem` |

**Point qui simplifie beaucoup** : `OutputItemDoneUpdate.Item` livre l'élément *déjà assemblé*. Il
n'y a donc aucun réassemblage manuel des arguments d'outils à faire, alors que le flux les envoie
bel et bien morceau par morceau (`FunctionCallArgumentsDeltaUpdate`, qu'on ignore). C'est ce qui
permet à la boucle de rester quasi identique à sa version non-streamée.

`SendMessageAsync` renvoie un `AssistantReply` (`Services/AssistantReply.cs`) — texte **plus**
liste des outils — et accepte un `IProgress<ReplyUpdate>?` optionnel pour l'affichage en direct.
Deux fonctions locales évitent d'oublier de publier :

```csharp
void AddStep(string label)
{
    if (toolSteps.Count > 0 && toolSteps[^1] == label) return;  // le flux répète les recherches web
    toolSteps.Add(label);
    Report();
}

void Report() => progress?.Report(new ReplyUpdate(answer.ToString(), string.Join("\n", toolSteps)));
```

Chaque `ReplyUpdate` porte l'état **complet** (tout le texte depuis le début, toutes les étapes) et
non le seul nouveau morceau. L'affichage n'a donc rien à assembler, et appliquer deux fois le même
état est sans effet — ce qui rend l'ordre d'arrivée des notifications sans importance.

Le texte des tours précédents est **conservé** d'un tour d'outil au suivant, séparé par une ligne
vide. En non-streamé, un préambule écrit avant un appel d'outil était simplement perdu ; en
streaming l'utilisateur l'a déjà lu, l'effacer serait pire.

Trois points non évidents, tous issus de bugs réels :

- **La liste renvoyée est la seule source fiable ; le `IProgress` ne sert qu'à l'affichage.**
  `Progress<T>.Report()` ne fait que *mettre en file* son callback sur le thread UI, il ne
  l'exécute pas sur place. Quand `MainPage` collectait les étapes depuis ce callback, une étape
  signalée juste avant le `return` arrivait **après** que `MainPage` ait déjà construit le message
  — la liste était vide. C'est pour cette raison que `toolSteps` vit dans le service, rempli de
  façon synchrone. Ne jamais refaire de l'affichage la source de vérité des données.
- **La recherche web n'est pas dans `functionCalls`.** Exécutée chez OpenAI, elle n'a pas
  d'équivalent dans notre `ToolRegistry` : c'est un événement de flux à part. En streaming on
  l'apprend *pendant* qu'elle a lieu, ce qui n'était pas le cas en non-streamé (où il fallait
  chercher un `WebSearchCallResponseItem` dans les items reçus, donc après coup).
- **Les noms des types de streaming ont été vérifiés par réflexion**, pas devinés. Le SDK ne les
  documente pas (surface expérimentale) et un nom deviné avait déjà produit un bug silencieux :
  un test du genre `GetType().Name.Contains("WebSearch")` compile toujours et ne prévient jamais
  quand il ne correspond à rien. Préférer les vrais types, que le compilateur vérifie.

Côté interface, voir [ui-rendering.md](ui-rendering.md) pour la bulle d'attente et l'affichage.

## 5. Les trois garde-fous

Ce sont les décisions les plus importantes de cette architecture. Chacune répond à une
façon précise dont le système pourrait casser.

### 5.1 `MaxToolIterations` — contre la boucle infinie

```csharp
private const int MaxToolIterations = 5;
```

Rien ne garantit qu'un modèle s'arrête. Il peut rappeler le même outil indéfiniment (par
exemple si le résultat ne le satisfait pas). Sans plafond : l'app se figerait et
consommerait des appels API **payants** sans limite.

### 5.2 `ToolRegistry.ExecuteAsync` — la frontière d'erreur

```csharp
try
{
    return await tool.ExecuteAsync(argumentsJson);
}
catch (Exception ex)
{
    return $"L'outil « {name} » a échoué : {ex.Message}";
}
```

Cette méthode **ne lève jamais d'exception**. Un `catch (Exception)` général est
habituellement une mauvaise pratique — ici c'est le comportement voulu : un outil qui plante
ne doit pas faire échouer tout le tour de conversation. L'erreur est renvoyée **au modèle
sous forme de texte**, et il peut alors se corriger, réessayer, ou l'expliquer à
l'utilisateur.

Le cas « outil inconnu » est traité de la même façon (`"Outil inconnu : {name}"`), car un
modèle peut halluciner un nom d'outil qui n'existe pas.

### 5.3 `ToolArguments` — contre le JSON mal formé

```csharp
public string GetString(string name) =>
    root.ValueKind == JsonValueKind.Object
    && root.TryGetProperty(name, out var value)
    && value.ValueKind == JsonValueKind.String
        ? value.GetString() ?? string.Empty
        : string.Empty;
```

Un `JsonElement.GetProperty("to")` sur un champ absent lève une `KeyNotFoundException`.
Comme `strictModeEnabled` est à `false`, ça peut arriver. `GetString` renvoie donc une
chaîne vide plutôt que d'exploser, et **chaque outil valide lui-même** ses champs
obligatoires — comme `SendEmailTool` :

```csharp
if (string.IsNullOrWhiteSpace(to))
    return "Adresse du destinataire manquante : demande-la à l'utilisateur avant d'envoyer.";
```

Noter la formulation : ce n'est pas un message d'erreur pour l'humain, c'est une
**instruction adressée au modèle**.

### 5.4 Bonus : la confirmation humaine

`SendEmailTool` et `SendSmsTool` déclenchent une action **irréversible et visible de
l'extérieur**. Tous deux passent par `DialogService.ConfirmAsync` avant d'agir :

```csharp
var confirmed = await DialogService.ConfirmAsync(
    "Confirmer l'envoi", $"Envoyer un email à {to} ?...", "Envoyer", "Annuler");

if (!confirmed)
    return "L'utilisateur a refusé l'envoi de cet email.";
```

C'est le dernier verrou : même si le modèle se trompe de destinataire, rien ne part sans un
clic humain. `GetWeatherTool`, qui ne fait que lire une donnée publique, n'en a pas besoin.

## 6. Un exemple complet, tour par tour

Demande de l'utilisateur : *« Quelle météo à Lyon ? Envoie-la à kyle@exemple.fr »*

| Tour | Ce que le modèle renvoie | Ce que fait Nox |
|---|---|---|
| 1 | `get_weather({"location": "Lyon"})` | Appelle Open-Meteo, injecte `"Météo à Lyon : 21°C, vent 8 km/h, ciel dégagé."` |
| 2 | `send_email({to, subject, body})` avec la météo rédigée dans le corps | Ouvre le popup de confirmation. L'utilisateur accepte → injecte `"Email envoyé avec succès."` |
| 3 | *du texte* : « C'est fait ! Il fait 21°C à Lyon, j'ai envoyé le détail à Kyle. » | `functionCalls.Count == 0` → on sort de la boucle et on affiche. |

Trois requêtes API pour un seul message envoyé par l'utilisateur.

## 7. Ajouter un nouvel outil

Deux étapes, pas plus.

**1.** Créer la classe dans `Services/Tools/` :

```csharp
namespace Nox.Services.Tools;

public class GetTimeTool : ITool
{
    public string Name => "get_current_time";

    public string Description =>
        "Donne la date et l'heure actuelles sur l'appareil de l'utilisateur.";

    public string ParametersSchemaJson => """
        { "type": "object", "properties": {} }
        """;

    public Task<string> ExecuteAsync(string argumentsJson) =>
        Task.FromResult($"Nous sommes le {DateTime.Now:dddd d MMMM yyyy}, il est {DateTime.Now:HH:mm}.");
}
```

**2.** L'enregistrer dans le constructeur d'`OpenAiService` :

```csharp
toolRegistry.Register(new GetTimeTool());
```

C'est tout — la boucle et les garde-fous s'appliquent automatiquement. Points de vigilance :

- Soigner la `Description` : c'est elle qui déclenche (ou non) l'outil.
- Ne jamais laisser une exception s'échapper si tu peux renvoyer un message utile au modèle.
- Si l'outil agit sur le monde extérieur (envoi, suppression, paiement…), ajouter une
  confirmation `DialogService`.
- Sur `Register`, le dictionnaire est indexé par nom : deux outils du même nom, et le second
  écrase silencieusement le premier.

## 8. Limites actuelles

Constatées dans le code, à garder en tête avant d'y toucher :

- **Les appels d'outils ne sont pas renvoyés au modèle au tour suivant.** `ChatMessage.ToolSteps`
  garde bien une trace en base, mais c'est un **libellé pour l'utilisateur**, pas un élément de
  conversation : `InputItems` est reconstruit à partir des seuls textes utilisateur et assistant.
  Au tour suivant, le modèle ne sait donc plus qu'il a consulté la météo, seulement ce qu'il en a
  dit dans sa réponse. Les arguments passés à l'outil et son résultat brut, eux, sont bien perdus.
- **Le retour visuel reste une indication, pas une progression fine.** La réponse arrive bien en
  streaming et la bulle d'attente nomme les outils lancés (§4 étape F), mais il n'y a ni
  pourcentage, ni distinction entre « outil lancé » et « outil terminé ».
- **Le rendu Markdown en direct a un coût.** `MarkdownView` reconstruit tout son arbre à chaque
  changement ; il plafonne donc sa cadence à un rendu par 100 ms (voir
  [ui-rendering.md](ui-rendering.md)). Sur une réponse très longue, chaque rendu coûte plus cher
  que le précédent puisque le texte grossit. Si ça devient gênant, l'option envisagée était
  d'afficher du texte brut pendant le flux et de ne passer au Markdown qu'à la fin.
- **Aucune limite de coût globale.** `MaxToolIterations` borne les tours d'un seul message,
  pas la consommation totale.
- **Pas de délai d'expiration sur la boucle entière.** Chaque outil a le sien
  (`GetWeatherTool` : 10 s), mais une confirmation de `DialogService` que personne ne clique
  bloque indéfiniment.
- **`SendMessageAsync` n'accepte pas de `CancellationToken`** : impossible d'annuler un envoi
  en cours.
