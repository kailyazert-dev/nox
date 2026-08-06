# Rendu des messages et dictée vocale

> Lire ce fichier dès qu'une tâche touche `MarkdownView`, `MessageTemplateSelector`, les gabarits
> de bulles de `MainPage.xaml`, ou le bouton micro.

## Rendu Markdown dans les bulles

Les réponses du modèle sont rendues en Markdown (gras, italique, code inline, blocs de code,
listes à puces et numérotées, titres, citations, liens cliquables, tableaux) ; les messages de
l'utilisateur, non. Trois pièces :

- **`Views/MarkdownView.cs`** — un `ContentView` maison avec les propriétés bindables
  `MarkdownText` et `TextColor`. Il analyse le texte avec **Markdig** et
  construit un `VerticalStackLayout` de `Label`s à partir de l'arbre blocs/inlines, plutôt que
  d'utiliser un contrôle markdown tiers. À noter : un `Span` MAUI n'a pas de
  couleur de fond, donc le code inline se distingue par la couleur et les blocs de code par une
  `Border` teintée — pas par une police à chasse fixe (laissée par défaut, par prudence
  multiplateforme).
- **`Views/MessageTemplateSelector.cs`** — un `DataTemplateSelector` qui choisit entre **deux**
  gabarits : **assistant** (`MarkdownView`) et **utilisateur** (`Editor` en lecture seule, pour que
  le texte reste sélectionnable et modifiable). Les deux gabarits et le sélecteur vivent dans les
  `ContentPage.Resources` de `MainPage.xaml` ; le `CollectionView.ItemTemplate` pointe vers le
  sélecteur. L'état d'attente n'est **pas** un troisième gabarit — voir la section suivante.
- **Compromis assumé** : la bulle du modèle perd la sélection de texte à la souris (un `Label`
  n'est pas un `Editor`), mais le bouton copier (📋) de chaque bulle couvre ce besoin. Les bulles
  utilisateur gardent leur `Editor` et ses possibilités de sélection/édition.

Markdig est une `PackageReference` de `Nox.csproj` — voir [android.md](android.md) pour la règle
de restore Android après ajout d'un package.

**`MarkdownView` a un second consommateur** depuis l'ajout de la consultation des documents :
`KnowledgeSettingsView` l'utilise pour afficher le contenu d'un document de la base de
connaissances, sur le fond de la popup de réglages et non sur le fond de page. Deux conséquences
avant d'y toucher : le `TextColor` par défaut (blanc) n'est valable que pour la bulle du modèle,
tout autre appelant doit fournir le sien ; et une régression de rendu se voit désormais à deux
endroits, pas seulement dans le chat.

### Couleurs : la bulle du modèle est transparente

La bulle du modèle n'a **pas de fond** (`ChatMessage.BubbleColor` renvoie `Colors.Transparent` pour
un message assistant). Sa réponse s'affiche donc directement sur le fond de page, qui est **blanc en
thème Clair et presque noir en thème Sombre** (style `Page` dans `Resources/Styles/Styles.xaml`).
Conséquence : **aucune couleur de ce rendu ne peut être écrite en dur.**

- Côté gabarit, les couleurs vivent dans les `ContentPage.Resources` de `MainPage.xaml` par paires
  (`ModelTextLight`/`ModelTextDark`, `ModelMuted*`, `ModelRule*`) et sont consommées via
  `{AppThemeBinding Light=… Dark=…}`.
- Côté `MarkdownView`, même principe en C# : `CodeColor`, `LinkColor` et `CodeBlockBackground` sont
  des propriétés calculées qui choisissent entre deux constantes selon
  `Application.Current.RequestedTheme`.
- **Pourquoi un `AppThemeBinding` et non une propriété de `ChatMessage`** : une propriété C# ne se
  réévalue pas quand l'utilisateur change de thème dans les Paramètres, alors qu'un `AppThemeBinding`
  se met à jour tout seul. `ChatMessage.TextColor` ne sert donc plus qu'à la bulle **utilisateur**,
  dont le fond bleu ne dépend pas du thème.
- **`MarkdownView` n'a pas besoin de s'abonner au changement de thème** : son `TextColor` vient d'un
  `AppThemeBinding`, il change donc avec le thème, ce qui déclenche déjà `ScheduleRebuild()` — et
  `Rebuild()` relit le thème courant au passage.

### Un bloc non géré disparaît sans erreur

Le `switch` de `RenderBlock` n'a **pas de `default`** : un type de bloc qu'il ne connaît pas n'est
tout simplement pas affiché, sans exception ni avertissement. D'où deux règles qui vont ensemble :

- **Le pipeline Markdig (`MarkdownView.Pipeline`) n'active que les extensions dont le rendu est
  écrit ici.** Aujourd'hui : `UsePipeTables()`, rien d'autre. Ne pas le remplacer par
  `UseAdvancedExtensions()` — cela ferait apparaître d'un coup une dizaine de types de blocs
  (notes de bas de page, listes de tâches, figures…) qui seraient tous parsés puis silencieusement
  jetés. Le texte concerné disparaîtrait de l'écran au lieu de rester en syntaxe brute.
- **Réciproquement, ajouter un `case` ne suffit pas** si l'extension correspondante n'est pas
  activée : sans `UsePipeTables()`, un tableau n'est jamais construit comme tel par Markdig, ses
  lignes deviennent un paragraphe ordinaire et s'affichent avec leurs barres verticales. C'était
  précisément le symptôme avant l'ajout des tableaux.

### Tableaux

`BuildTable` construit un `Grid` MAUI : **toutes les colonnes en largeur `*`**, donc partagées à
égalité, avec des cellules qui reviennent à la ligne plutôt que de déborder. Deux détails qui ont
leur raison :

- **Un filet entre chaque rangée**, pas seulement sous l'en-tête. Avec des colonnes étroites, les
  cellules occupent plusieurs lignes et sans séparateur on ne voit plus où une rangée s'arrête.
- **Les cellules sont en `TableFontSize` (13) et non `BaseFontSize` (15)**, et cette taille est
  portée par `InlineStyle.FontSize` jusque dans chaque `Span`. Régler le `FontSize` du `Label` ne
  suffirait pas : un `Span` ignore la taille de police du `Label` qui le contient. C'est du confort
  de lecture, pas une contrainte — revenir à `BaseFontSize` ne casse rien.

Les alignements de colonne déclarés dans le Markdown (`|:---|---:|`) sont ignorés.

### Cadence de rendu plafonnée (indispensable au streaming)

`Rebuild()` ré-analyse **tout** le texte avec Markdig et reconstruit **tout** l'arbre de `Label` :
il n'y a pas de mise à jour incrémentale. Pendant le streaming d'une réponse, `MarkdownText` change
environ 40 fois par seconde, ce qui figerait l'interface. `MarkdownView` limite donc lui-même sa
cadence à **un rendu par 100 ms** (`MinRebuildIntervalMs`), et non l'appelant : ainsi tout usage de
la vue est protégé, présent et futur.

Trois points à ne pas casser en y touchant :

- **Le premier rendu est immédiat.** Le `Stopwatch` n'est pas démarré à la construction, c'est ce
  qui distingue ce premier appel. Sans cette exception, chaque bulle serait vide pendant 100 ms à
  l'ouverture d'une conversation — pire que le problème résolu.
- **Un rendu déjà programmé n'est pas doublé**, et il relit `MarkdownText` au moment de s'exécuter.
  C'est ce qui garantit que le texte final est toujours rendu, même si le flux s'arrête entre deux
  battements : la dernière valeur est forcément prise.
- **Le Markdown incomplet est assumé.** Au milieu d'un `**gras`, les astérisques s'affichent puis
  disparaissent. C'est le compromis accepté du rendu en direct ; l'alternative écartée était
  d'afficher du texte brut pendant le flux et de ne passer au Markdown qu'à la fin.

## Bulle d'attente et mention des outils utilisés

Pendant que le modèle réfléchit, une **bulle provisoire** occupe la place de la réponse : un
`ActivityIndicator` qui tourne, « Nox réfléchit… », la liste des outils déjà lancés qui s'empile en
dessous, puis **la réponse elle-même qui s'écrit en direct** (streaming, rendue en Markdown au fil
de l'eau). Quand le flux se termine, le spinner disparaît et les mêmes outils sont rappelés en petit
texte gris sous la réponse, séparés par un filet.

L'ordre des trois zones suit la chronologie : spinner, puis outils, puis texte.

Comment ça tient ensemble :

- **Un seul `ChatMessage`, un seul gabarit, du début à la fin.** `AssistantMessageTemplate`
  (`MainPage.xaml`) contient les deux états : le bloc spinner + outils est masqué par
  `IsVisible="{Binding IsPending}"`, le bouton copier par `IsNotPending`. `OnSendClicked` crée la
  bulle avec `IsPending = true`, la remplit sur place, puis bascule `IsPending` à `false` dans un
  `finally` — même en cas d'erreur, sinon le spinner tournerait indéfiniment. La bulle n'est **jamais
  retirée ni remplacée**.
- **Pourquoi pas un gabarit d'attente séparé** — c'était la version précédente, et elle faisait
  *clignoter* la bulle à la fin de chaque réponse. Un `DataTemplateSelector` n'est consulté qu'une
  fois, à l'entrée de l'élément dans la `CollectionView` : basculer `IsPending` ne ferait pas
  rechoisir le gabarit, il fallait donc retirer la bulle d'attente et ajouter un autre `ChatMessage`.
  Ces deux changements de collection déclenchent les animations natives d'insertion/suppression de la
  liste (une `ListView` WinUI sur Windows) — d'où la bulle qui disparaissait puis réapparaissait en
  fondu. **Ne pas remettre de critère variable dans le sélecteur** : c'est exactement ce piège.
- **`ChatMessage` implémente `INotifyPropertyChanged`** parce que la bulle est affichée *avant*
  d'être remplie. `Text`, `StatusText`, `IsPending` et `ToolSteps` changent tous alors qu'elle est
  déjà à l'écran, et notifient donc leurs changements — `ToolSteps` y compris, depuis que la bulle
  n'est plus remplacée : elle est désormais renseignée en direct, à la toute fin du flux.
  `IsNotPending` est un simple inverse de `IsPending` (XAML ne sait pas inverser un booléen sans
  convertisseur), notifié en même temps que lui.
- **Un seul défilement automatique**, à l'envoi (`ScrollMessageToTop`) : c'est le seul `ScrollTo` du
  fichier. Voir la section suivante.
- **`ToolSteps`** est une **colonne persistée** (les outils, un par ligne), pas une propriété
  `[Ignore]` : la mention reste lisible quand on rouvre la conversation plus tard. Les booléens
  `HasStatusText` / `HasToolSteps` ne servent qu'à masquer libellé et filet quand il n'y a rien à
  montrer — le filet et son texte sont regroupés dans une même pile pour ne pas laisser un trait
  orphelin.
- **Instantané de l'historique.** La bulle de réponse vit dans la collection `messages`, qui est
  aussi l'historique envoyé à l'API. `OnSendClicked` copie donc l'historique (`messages.ToList()`)
  **avant** de l'ajouter, sinon on transmettrait un message assistant vide au modèle.
- **`StatusText` est vidé à la fin.** Les mêmes outils sont alors affichés par `ToolSteps` dans la
  bulle terminée ; sans ce nettoyage, la liste apparaîtrait deux fois.
- **La liste des outils ne vient jamais de l'affichage** — elle est renvoyée par le service dans
  `AssistantReply`. La raison (une course avec `Progress<T>`) est détaillée dans
  [tool-calling.md](tool-calling.md).

## Défilement de la zone de chat

**Un seul défilement automatique** : à l'envoi, la question de l'utilisateur remonte en haut de
l'écran (`ScrollMessageToTop`, défilement animé), ce qui libère toute la hauteur restante pour la
réponse. C'est le seul appel à `ScrollTo` de l'application, et la `CollectionView` n'écoute pas
l'événement `Scrolled`. Partout ailleurs la vue reste où l'utilisateur l'a laissée.

**Le footer vide de la `CollectionView` fait partie de ce mécanisme**, ce n'est pas de la décoration.
`ScrollTo` ne défile jamais au-delà de la fin de la liste : quand la réponse sous la question est
courte, il n'y a pas assez de hauteur et la question s'arrête à mi-écran. Le `BoxView` transparent
`ChatBottomSpacer` (placé dans `CollectionView.Footer`) garantit toujours **un écran de hauteur
disponible après le dernier message**, ce qui permet au défilement d'aller jusqu'en haut.
`UpdateChatBottomSpacer` lui donne la hauteur de `MessagesView` et la recalcule à chaque
`SizeChanged` de celle-ci — on écoute la `CollectionView` et non la page, puisque la barre de saisie
occupe une partie de la fenêtre.

Pas de boucle de mise en page : `MessagesView` a `VerticalOptions="Fill"` dans une ligne `*` de
`Grid`, sa hauteur lui est donc imposée par la grille et ne dépend pas de son contenu.

Compromis assumé de cette solution simple : la hauteur du footer est **fixe** (un écran), pas
recalculée en fonction de la longueur de la réponse. On peut donc toujours descendre d'un écran de
vide sous une réponse longue. La variante « comme ChatGPT » consisterait à rétrécir le footer à
mesure que la réponse grandit (`hauteur d'écran − hauteur de la bulle`), ce qui demande de mesurer
la bulle en direct depuis le gabarit et risque de faire trembler la mise en page pendant le
streaming — écarté pour cette raison.

**`ItemsUpdatingScrollMode="KeepScrollOffset"` est indispensable à ça** et ne doit pas être retiré.
La valeur par défaut, `KeepItemsInView`, ne veut pas dire « ne bouge pas » mais « garde le
**premier** élément de la liste à l'écran » : à chaque `messages.Add(...)` — donc à chaque envoi —
la vue se recalait d'elle-même sur le premier message de la conversation. L'ancien
`ScrollMessageToTop` masquait ce saut en repartant aussitôt vers la question ; sans lui, il devient
visible. `KeepScrollOffset` conserve simplement la position courante.

Cette limitation à un seul défilement est un choix explicite, pas un état inachevé. Une version
précédente suivait aussi le texte pendant le streaming, recadrait sur la réponse terminée et sautait
au dernier message à l'ouverture d'une conversation ; ces trois comportements ont été retirés à la
demande, parce que les mouvements automatiques gênaient la lecture. Conséquence acceptée : à
l'ouverture d'une conversation on arrive **en haut** de la liste, pas sur le dernier message.

Si le sujet revient un jour, ne pas rajouter un `ScrollTo` isolé au point qui semble le plus
pratique : ce défilement était difficile à régler correctement, et les pièges rencontrés à l'époque
sont toujours d'actualité —

- `ScrollTo` calcule sa cible depuis la hauteur **mesurée** de la bulle. Pendant le streaming cette
  hauteur change en permanence : appelé à chaque morceau reçu (~40/s), il travaille sur une mesure
  périmée, atterrit à côté, puis se corrige au morceau suivant, ce qui produit des sauts
  apparemment aléatoires. Il fallait l'espacer (250 ms) plus que la cadence de rendu du Markdown
  (100 ms) pour lui laisser une mise en page stabilisée.
- Un défilement non animé déclenché pendant un défilement animé **coupe l'animation net** — d'où un
  délai de grâce après l'envoi.
- Pour savoir si l'utilisateur veut encore être suivi, se fier au **sens** du défilement (avec un
  seuil, ~20 px, contre nos propres micro-corrections) et non à « le dernier message est-il
  visible ? » : ce second critère, plus intuitif, casse le suivi dès qu'une question dépasse la
  hauteur de la fenêtre, puisque la bulle de réponse est alors hors écran.

Les libellés lisibles (« Consultation de la météo » plutôt que `get_weather`) sont produits par
`OpenAiService.DescribeTool`, et non par une propriété de `ITool` : ce texte ne sert qu'à
l'affichage. Un outil non listé retombe sur son nom technique, il n'y a donc rien d'obligatoire à
ajouter en créant un outil.

## Dictée vocale (speech-to-text)

Le bouton 🎤 de la barre de saisie (`MainPage`) dicte la parole dans `MessageEntry` : il
**remplit le champ de texte pour relecture** au lieu d'envoyer automatiquement. Construit sur le
`SpeechToText` natif de **`CommunityToolkit.Maui`** (`SpeechToText.Default`, un `ISpeechToText`),
donc la reconnaissance tourne sur le moteur intégré à l'appareil : gratuit, aucun audio envoyé.
Ce n'est **pas** l'API de transcription d'OpenAI.

- **Initialisation du toolkit** : `MauiProgram` doit appeler `.UseMauiCommunityToolkit()`, sinon
  `SpeechToText` (et les Toasts) ne fonctionnent pas.
- **Déroulé** (`OnMicClicked` dans `MainPage.xaml.cs`) : demander `Permissions.Microphone` *et*
  `speechToText.RequestPermissions(...)`, puis `StartListenAsync` avec
  `Culture = fr-FR, ShouldReportPartialResults = true`. Les résultats partiels arrivent en texte
  cumulatif (on écrase `MessageEntry`, préfixé par ce qui était déjà tapé — voir `Combine`). Les
  événements peuvent être levés hors du thread UI : les gestionnaires repassent par
  `MainThread.BeginInvokeOnMainThread`.
- **Écoute continue** — le point non évident. Le moteur natif d'Android s'arrête tout seul après
  un court silence, donc un utilisateur qui marque une pause avant de parler serait manqué.
  L'écoute est donc traitée comme une *session* : `StartSessionAsync` lève un drapeau
  `userWantsToListen` et lance une première passe ; à chaque fin de passe (silence, expiration ou
  phrase terminée) le texte reconnu est replié dans `micBaselineText` — pour que la phrase
  suivante s'ajoute au lieu de remplacer — et une nouvelle passe démarre tant que le drapeau est
  levé. L'écoute ne s'arrête vraiment que sur ⏹ (`StopListeningAsync` baisse le drapeau en
  premier). Compromis : Android peut émettre un bip court entre deux passes.
- **Android** : nécessite `RECORD_AUDIO` dans `AndroidManifest.xml`, plus une entrée `<queries>`
  pour `android.speech.RecognitionService` (sans quoi Android 11+ ne voit pas le moteur de
  reconnaissance).

**Version MAUI épinglée** : `CommunityToolkit.Maui` 15 exige MAUI ≥ 10.0.60, donc `Nox.csproj`
fixe `<MauiVersion>10.0.60</MauiVersion>` (au-dessus du 10.0.0 par défaut de la charge de
travail) pour éviter une erreur de downgrade NU1605. Remonter le toolkit peut imposer de remonter
cette version aussi.

Prévu mais pas construit : la **synthèse vocale** (le modèle lit les réponses à voix haute) pour
un mode mains libres — MAUI Essentials fournit un `TextToSpeech` intégré et gratuit.
