# RAG — réponses à partir des documents de l'utilisateur (`Services/Rag/`)

> Lire ce fichier dès qu'une tâche touche `Services/Rag/`, `SearchKnowledgeTool`,
> `KnowledgeSettingsView`, ou les tables `KnowledgeDocument` / `DocumentChunk`.

La fonctionnalité est **entièrement locale** : les chunks et leurs embeddings vivent dans le
fichier SQLite déjà existant, et la similarité est calculée en C#. Pas de base vectorielle, pas
de package NuGet supplémentaire, pas de bibliothèque native.

## La récupération est un outil, pas une injection de contexte

`SearchKnowledgeTool` est enregistré comme n'importe quel autre `ITool` : c'est **le modèle** qui
décide quand consulter les documents, et la boucle agentique de `SendMessageAsync` n'a eu besoin
d'aucune modification.

L'alternative (chercher à chaque message et préfixer les résultats à `Instructions`) a été
écartée : elle paie un appel d'embedding par message et pollue le contexte quand la question n'a
rien à voir. Conséquence directe de ce choix : **la `Description` de l'outil est la seule chose
qui pilote la décision de chercher du modèle.** Si la récupération ne se déclenche pas, c'est
cette chaîne qu'il faut ajuster, pas le code de recherche.

## L'écriture est un outil aussi (`SaveKnowledgeTool`)

Pendant en écriture de `SearchKnowledgeTool` : le modèle peut créer un document à partir de texte
qu'il a rédigé (typiquement la synthèse d'une recherche web). Il réutilise tel quel
`KnowledgeBase.IngestTextAsync`, qui accepte du texte brut et non un fichier — c'est
`KnowledgeSettingsView` qui lit le fichier, pas le service.

Deux garde-fous, pour la même raison : **il n'existe aucune annulation** une fois le document créé,
et chaque enregistrement coûte un appel d'embedding.

- La `Description` interdit explicitement d'enregistrer sans demande de l'utilisateur. Sans cette
  phrase, le modèle archive spontanément ce qu'il rédige et la base se remplit de bruit.
- `DialogService.ConfirmAsync` demande validation avant l'écriture, comme `SendEmailTool`. L'aperçu
  est tronqué à 300 caractères : une synthèse complète rendrait la popup plus haute que l'écran.

`SourcePath` vaut `"Généré par Nox"` et non un chemin de fichier — c'est ce qui distingue, dans la
liste des documents, ce que le modèle a rédigé de ce que l'utilisateur a importé.

## La modification est un troisième outil (`UpdateKnowledgeTool`)

`SaveKnowledgeTool` ne fait que **créer**. Sans contrepartie, chaque « retiens que… » sur un sujet
déjà couvert ajoutait une fiche de plus : la base grossissait en doublons, et surtout deux documents
pouvaient se contredire sans qu'aucun n'indique lequel était à jour. `update_knowledge` comble ce
trou avec deux modes et un paramètre d'absorption :

- **`enrich`** — concatène le nouveau texte à la fin du document. C'est le mode courant, et le seul
  qui ne détruit rien. Il est aussi le seul à ne **pas** exiger que le modèle ait lu le document :
  la concaténation se fait dans le code, à partir de `Content`.
- **`merge`** — réécrit tout ou partie du contenu. C'est le seul mode valable quand l'information
  nouvelle *contredit* le document. La popup dit explicitement que l'ancien contenu sera perdu.
- **`absorb_document_id`** — supprime un second document après la mise à jour, une fois son contenu
  intégré au premier. C'est ce qui rend la *réunion de deux fiches* possible depuis la conversation.

Les modes portent le nom de **l'intention de l'utilisateur** et non de l'opération technique
(`append` / `replace`), parce que le modèle les choisit en lisant la `Description` : il rattache
beaucoup plus fiablement un mode à un verbe que l'utilisateur emploie réellement. La `Description`
cite donc littéralement ces verbes — « enrichis », « complète » d'un côté, « fusionne », « corrige »,
« mets à jour » de l'autre. Avec les noms techniques, un « corrige ma fiche » partait en simple
ajout, ce qui laissait l'information fausse en place juste au-dessus de la bonne.

`NormalizeMode` tolère malgré tout `append`, `add`, `replace` et `rewrite` : le modèle propose
parfois le vocabulaire habituel des API, et refuser pour ce seul motif coûterait un aller-retour
alors que l'intention ne fait aucun doute. En revanche il n'y a **pas de mode par défaut** : deviner
`enrich` laisserait l'information fausse à côté de la bonne, deviner `merge` détruirait du contenu
que le modèle voulait garder. Un mode absent ou inintelligible renvoie une erreur au modèle plutôt
qu'une écriture au hasard.

### Le point faible de `merge`, et l'avertissement qui le couvre

`merge` est le seul mode qui puisse perdre du contenu, et il échoue toujours de la même façon : le
modèle n'a lu du document que ce que `search_knowledge` lui a renvoyé (`DefaultTopK = 5` extraits,
toutes fiches confondues), et il le réécrit amputé du reste **en croyant l'avoir intégré en entier**.
Rien dans les données ne permet de le détecter à coup sûr.

`ShrinkWarning` couvre le symptôme : si le nouveau texte fait moins de `ShrinkWarningRatio` (0.7) de
la taille actuelle, la popup ajoute un avertissement chiffré et renvoie l'utilisateur vers
Réglages → Documents. C'est un signal, **pas un refus** — un raccourcissement peut être exactement ce
que l'utilisateur a demandé, et lui seul peut trancher.

La correction de fond serait un outil `get_knowledge_document(document_id)` renvoyant le `Content`
intégral (la colonne et `FindDocumentAsync` existent déjà) ; il resterait à décider d'un plafond de
taille pour ne pas envoyer 50 000 caractères dans le contexte à chaque appel.

L'ordre des opérations compte à deux endroits, pour la même raison — ne jamais détruire avant
d'avoir sécurisé le remplacement :

- `KnowledgeBase.ReplaceTextAsync` vectorise **avant** de supprimer les anciens chunks. Un appel
  API raté après la suppression rendrait introuvable un document qui fonctionnait avant la mise
  à jour.
- La suppression de l'`absorb_document_id` vient **après** un `ReplaceTextAsync` réussi. Dans l'autre
  sens, un échec aurait détruit le second document sans que son contenu ait rejoint le premier.

### `KnowledgeDocument.Content` est le prérequis de tout ça

Les chunks se chevauchent de 480 caractères : les recoller ne redonne pas l'original. Modifier un
document suppose donc de conserver son texte intégral à part, d'où la colonne `Content` (plus
`UpdatedAt`, qui alimente le `Summary` affiché dans la liste). Ajouter ces colonnes n'a demandé
**aucune migration** — `CreateTableAsync` crée les colonnes manquantes sur une base existante.

Conséquence à connaître : les documents ingérés **avant** cette colonne ont un `Content` vide.
`CanBeUpdated` les repère, et le mode `enrich` les refuse en expliquant pourquoi (on ne peut pas
ajouter à un texte qu'on ne sait pas lire). Le mode `merge`, lui, reste possible : il n'a pas
besoin de l'ancien texte — mais `ShrinkWarning` ne peut alors rien vérifier, faute de taille de
référence.

## La détection de doublon, et ce qu'elle ne sait pas faire

`KnowledgeBase.FindSimilarDocumentsAsync` est appelée **avant écriture** à tous les points d'entrée
de la base : `SaveKnowledgeTool`, et les deux boutons de `KnowledgeSettingsView` (import de fichier
et rédaction directe). Les réactions diffèrent, et c'est voulu — côté outil c'est un **refus** (rien
n'est écrit, le modèle reçoit les documents proches et la consigne d'utiliser `update_knowledge`),
côté saisie manuelle un simple **avertissement** (« Importer quand même »), parce que là c'est
l'utilisateur lui-même qui a fourni le texte.

Deux détails d'implémentation qui ne se devinent pas :

- **On ne vectorise que le premier chunk** du texte candidat, pas le texte entier : l'API
  d'embeddings plafonne autour de 8 000 tokens et un document peut dépasser, ce qui ferait échouer
  l'appel. Comparer *tous* les chunks stockés, en revanche, est gratuit — ils sont déjà en base.
- **Le score d'un document est celui de son meilleur chunk**, pas sa moyenne. Dans un document de
  trente pages, une moyenne diluerait le seul paragraphe qui fait réellement doublon jusqu'à le
  faire passer sous le seuil.

Et la limite de fond, à garder en tête avant de vouloir automatiser la fusion : **le cosinus mesure
le sujet, pas l'accord.** « La réunion est le mardi » et « la réunion n'est plus le mardi » ont un
score quasi identique, très élevé. Un doublon, un complément et une contradiction sont donc
indiscernables par le calcul. D'où la répartition des rôles retenue : **le code détecte le
recouvrement, le modèle lit les deux textes et décide, l'utilisateur confirme dans la popup.** Un
auto-merge purement algorithmique fusionnerait sans broncher deux documents qui se contredisent.

Dernier garde-fou, moins visible : `save_knowledge` accepte un `force`. Sans lui, un modèle
convaincu que son texte porte sur un autre sujet se ferait refuser en boucle jusqu'au plafond de
`MaxToolIterations`, et l'utilisateur n'obtiendrait jamais son document.

## Le pipeline, dans l'ordre

- **`TextChunker`** — découpe sur les frontières de paragraphe (`\n\n`) en chunks d'environ
  3200 caractères (≈ 800 tokens ; compter en caractères évite d'embarquer un tokenizer) avec un
  chevauchement de 480 caractères. Le chevauchement existe pour qu'une phrase à cheval sur une
  frontière reste trouvable — sans lui, aucun des deux chunks voisins ne porte son sens complet.
  Un paragraphe plus long que la limite est tranché de force par `SplitTooLongParagraph`, ce qui
  est précisément ce qui évite une boucle infinie sur un texte sans aucune ligne vide.
- **`EmbeddingService`** — client *distinct* de `OpenAiService` : les embeddings passent par
  `OpenAIClient.GetEmbeddingClient()` avec un autre modèle. Les requêtes sont groupées par 50 ;
  l'API renvoie les résultats dans l'ordre des entrées, ce qui permet à `KnowledgeBase` de
  ré-apparier vecteurs et chunks par position. **L'identifiant du modèle est un `const` et doit
  rester identique entre l'ingestion et la recherche** — deux modèles différents produisent des
  vecteurs incomparables (souvent de tailles différentes), donc le changer impose de tout
  ré-ingérer.
- **`VectorMath`** — conversion `float[]` ↔ `byte[]` via `MemoryMarshal` pour la colonne BLOB
  (1536 dimensions = 6144 octets par chunk), plus la similarité cosinus. L'endianness n'est pas
  normalisée : la base est locale à l'appareil et toutes les architectures cibles sont
  little-endian. `CosineSimilarity` renvoie `0` en cas de tailles incompatibles au lieu de lever
  une exception : un chunk issu d'un ancien modèle est donc ignoré au lieu de faire planter la
  recherche — ça échoue proprement, mais *silencieusement*.
- **`KnowledgeBase`** — `IngestTextAsync` calcule les embeddings **avant** d'écrire dans SQLite,
  pour qu'un appel API raté ne laisse pas un document sans aucun chunk. `SearchAsync` lit la
  table des chunks **avant** d'embarquer la requête, pour éviter un appel payant quand la base
  est vide.

## Les trois réglages

Tous dans `KnowledgeBase` :

- **`MinimumSimilarity` (0.25)** — le réglage le plus susceptible d'avoir besoin d'ajustement.
  Le cosinus renvoie *toujours* un score, même pour des textes sans rapport ; sans plancher, une
  question hors sujet remonterait les cinq chunks les moins mauvais et le modèle les traiterait
  comme pertinents.
- **`DefaultTopK` (5)** — assez de couverture sans saturer la fenêtre de contexte.
- **`DuplicateSimilarity` (0.85)** — seuil de la détection de doublon. Beaucoup plus haut que
  `MinimumSimilarity`, et ce n'est pas un réglage plus strict du même problème : celui-ci compare
  une question courte à un extrait, celui-là deux extraits de même nature et de même longueur, dont
  les scores sont naturellement bien plus élevés. Les deux ne sont pas interchangeables.

## La recherche est exhaustive par choix

Chaque chunk stocké est comparé, sans index vectoriel. C'est acceptable jusqu'à environ
10 000 chunks (quelques dizaines de millisecondes) et c'est la raison pour laquelle la
fonctionnalité n'a aucune dépendance. Au-delà de ~50 000, remplacer `SearchAsync` par un vrai
index (extension `sqlite-vec`, ou pgvector côté serveur) ; rien d'autre dans le pipeline n'a à
changer.

## L'UI d'ingestion et de consultation

`Views/KnowledgeSettingsView.xaml` (Réglages → Documents) tient **deux panneaux dans une même
cellule de `Grid`**, dont un seul est visible à la fois (`ShowDetail`) :

- `DocumentListPanel` — une `Grid` à deux lignes (`Auto,*`) avec l'en-tête et les deux boutons
  d'entrée épinglés en ligne 0 et une `CollectionView` qui remplit la ligne 1. Délibérément **pas**
  une `ScrollView` enveloppant le tout comme les autres onglets de réglages : ça ferait défiler les
  boutons hors de vue, et un `BindableLayout` matérialiserait toutes les lignes au lieu de
  les virtualiser. Les deux boutons (**Télécharger un document**, qui ouvre le `FilePicker`, et
  **Rédiger un document**, qui ouvre l'éditeur vide) sont côte à côte dans une `Grid` `*,*` en
  `FontSize="12"` : empilés ils prendraient une ligne de plus à la liste, et à largeur naturelle
  ils déborderaient des 440 px de la popup — même arbitrage que la barre d'onglets de `MainPage`.
- `DocumentDetailPanel` — le `Content` du document sélectionné. Ni `DisplayAlert` (non défilable :
  un document de quelques milliers de caractères serait tronqué ou dépasserait de l'écran) ni page
  dédiée (les réglages sont un overlay in-app par choix).

L'ouverture passe par `SelectionMode="Single"` + `SelectionChanged`, et non par un
`TapGestureRecognizer` sur la ligne : le mécanisme natif ne se dispute pas le clic avec le bouton de
suppression et n'exige pas de fond opaque pour être cliquable. `SelectedItem` est remis à `null`
aussitôt — sinon retoucher *le même* document ne déclencherait plus rien, la sélection n'ayant pas
changé.

Un document au `Content` vide (importé avant l'ajout de la colonne) affiche un message
d'explication, pas un cadre vide qui passerait pour un bug. Il reste modifiable, et c'est même la
façon de le **réparer** : le texte saisi devient son contenu et les extraits sont recalculés dessus.

### Lecture et édition sont deux sous-modes, donc chaque zone existe en double

Un contrôle ne peut pas à la fois interpréter du Markdown et être modifiable. Le panneau de détail
contient donc les deux jeux de contrôles, et `ShowEditMode(bool)` bascule leurs `IsVisible` :

| | Lecture | Édition |
|---|---|---|
| Titre | `DetailTitleLabel` | `DetailTitleEntry` |
| Contenu | `DetailContentMarkdown` (`MarkdownView`) | `DetailContentEditor` (`Editor`) |
| Actions | `← Liste`, `✏ Modifier` | `Annuler`, `💾 Enregistrer` |

- **En édition, on montre le Markdown brut**, c'est-à-dire exactement ce qui est stocké et découpé
  en chunks. C'est cette source qu'il faut pouvoir corriger ; le rendu n'est pas réversible.
- Le `MarkdownView` doit recevoir un `TextColor` explicite : sa valeur par défaut est le **blanc**
  (elle est pensée pour la bulle du modèle sur fond de page), invisible sur le fond clair de la
  popup. Un `AppThemeBinding`, pas une couleur en dur — voir
  [ui-rendering.md](ui-rendering.md#couleurs--la-bulle-du-modèle-est-transparente).
- L'`Editor` n'est **pas** dans un `ScrollView` : il gère son propre défilement, et deux
  défilements imbriqués se disputeraient la molette.
- **Deux boutons visibles au maximum**, la popup ne faisant que 440 px. Le retour à la liste est
  masqué en édition à dessein : sortir doit passer par Enregistrer ou Annuler, sinon on abandonne sa
  saisie sans s'en apercevoir. `Annuler` demande confirmation s'il y a des changements en cours.

**Rédiger un document réutilise ce mode édition**, avec `openedDocument` à `null` et le drapeau
`creatingNewDocument` à `true` — il n'y a pas de troisième panneau. Ce drapeau est indispensable à
trois endroits, chacun correspondant à une hypothèse du mode modification qui tombe : `Annuler`
revient à la **liste** (il n'existe aucune vue lecture pour un document pas encore créé, et
`ShowEditMode(false)` rouvrirait celui consulté juste avant), `HasUnsavedChanges` traite le moindre
caractère saisi comme une modification (il n'y a pas d'état d'origine à comparer), et
`OnSaveDocumentClicked` bifurque vers `CreateDocumentAsync` avant les comparaisons titre/contenu.
`SourcePath` vaut alors `"Rédigé dans Nox"`, troisième valeur possible à côté du chemin de fichier
d'un import et du `"Généré par Nox"` de `SaveKnowledgeTool`.

### Renommer ne coûte rien, réécrire coûte des embeddings

`OnSaveDocumentClicked` compare séparément le titre et le contenu, et ce n'est pas de la
micro-optimisation : **le titre n'est pas vectorisé**, il ne participe donc pas à la recherche.

- **Titre seul modifié** → un simple `UpdateDocumentAsync`. Gratuit, instantané, et possible **même
  sans clé API active** (le message d'erreur le précise).
- **Contenu modifié** → `KnowledgeBase.ReplaceTextAsync`, donc re-découpage et re-vectorisation.
  C'est le seul cas qui exige une clé.

Détail à ne pas « corriger » : le nouveau titre est posé sur l'objet *avant* l'appel à
`ReplaceTextAsync`, qui termine par un `UpdateDocumentAsync` écrivant toute la ligne. Le titre part
donc avec, sans seconde écriture.

`SourcePath` n'est volontairement **pas** modifié quand on édite un document importé : il garde la
trace de son origine. C'est le passage de « ajouté le… » à « modifié le… » dans le `Summary` qui
signale que le document a divergé du fichier d'origine.

`MainPage.OnShowKnowledgeTabClicked` construit une **nouvelle** instance de la vue à chaque
ouverture de l'onglet : la vue détail se referme donc d'elle-même, et la liste est rechargée, ce qui
fait apparaître au passage les documents que le modèle a créés ou mis à jour depuis la conversation.

Les fichiers sont lus via `file.OpenReadAsync()`, **pas** `File.ReadAllText` : sur Android le
fichier choisi est une URI `content://` que l'API fichier classique ne sait pas ouvrir. Seuls
`.txt` et `.md` sont acceptés aujourd'hui ; ajouter le PDF demande une bibliothèque d'extraction
de texte et ne touche que l'étape de lecture du fichier.
