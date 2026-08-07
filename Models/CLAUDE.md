# Models/

Plain data classes: `Conversation`, `ChatMessage`, `KnowledgeDocument`, `DocumentChunk`,
`Contact`, `ApiKeyEntry`. No business logic — persistence lives in
[../Data/CLAUDE.md](../Data/CLAUDE.md), behaviour in [../Services/CLAUDE.md](../Services/CLAUDE.md).

## `Contact` collides with a MAUI type — alias it

MAUI ships its own `Contact` (`Microsoft.Maui.ApplicationModel.Communication`, the device address
book API) and implicit usings make it visible everywhere, so a bare `Contact` is **ambiguous and
does not compile**. Every file handling our contacts therefore opens with
`using Contact = Nox.Models.Contact;` — `Data/ChatDatabase.cs`, `Views/ContactsSettingsView.xaml.cs`,
`Services/Tools/SearchContactsTool.cs`, `Services/Tools/SaveContactTool.cs`. A per-file alias rather
than a global one in the csproj: the rule stays visible where the code is read, and a new file that
forgets it fails with an error naming both types. XAML is unaffected (`x:DataType="models:Contact"`
is already namespace-qualified).

## A property with no `[Ignore]` becomes a column

Four of the five classes are sqlite-net table definitions, so **every** public property is persisted
unless marked `[Ignore]`. Computed and display-only members must carry it: `ChatMessage.Alignment` /
`BubbleColor` / `TextColor` / `HasText`, the whole pending-bubble group, and
`KnowledgeDocument.CanBeUpdated` / `Summary`. Forgetting it doesn't fail loudly — sqlite-net just
adds a column on the next `CreateTableAsync`, and a getter-only property then makes it silently
unwritable.

`[Indexed]` is used only where the code filters by that column repeatedly
(`DocumentChunk.DocumentId`, hit on every delete and re-chunk).

## Adding a property needs no migration — but old rows won't have the value

`CreateTableAsync` adds missing columns to an existing table, which is why `ChatMessage.ToolSteps`
and `KnowledgeDocument.Content` / `UpdatedAt` were added without a migration path. The cost is that
rows predating the column hold the default (empty string, `null`), and that state has to be handled
rather than assumed away. `KnowledgeDocument.CanBeUpdated` is the pattern to copy: an explicit
`[Ignore]` flag that reads "we don't have this data for this row" and gates the feature needing it —
here, appending to a document whose original text was never kept. See
[../docs/rag.md](../docs/rag.md).

## `ChatMessage` is not plain data, deliberately

It is the one model that depends on MAUI types (`LayoutOptions`, `Color`) and implements
`INotifyPropertyChanged`. The reason is the waiting bubble: `MainPage` adds the reply message to the
list *before* the answer exists and then fills the **same object** in place, from spinner to
streamed text to final reply. Replacing it with a second `ChatMessage` made the bubble flicker (the
item left the collection and another entered, with the native animations that triggers), so the
object must be able to announce its own changes. Details in
[../docs/ui-rendering.md](../docs/ui-rendering.md).

Consequence for anything touching `Text`, `ToolSteps`, `IsPending`, or `StatusText`: they must stay
`Set(ref …)`-backed properties, never auto-properties, or the live update stops reaching the UI.
Properties derived from them (`HasText`, `IsNotPending`, `HasStatusText`, `HasToolSteps`) are
notified manually from the setter — a new derived property needs its own `PropertyChanged` line
added there.

The inverted booleans (`IsNotPending`) exist because a XAML binding cannot negate a boolean without
a converter; they are not redundant getters.

Colours that must follow the light/dark theme are **not** here — `AppThemeBinding` in
`MainPage.xaml` handles those, since a C# property has no way to re-evaluate on a theme change.
`TextColor` can be a plain property only because it applies to the user bubble, whose blue
background never changes.

## `ApiKeyEntry` is the odd one out

It is **not** a SQLite table: the list is serialised as one JSON blob into `Preferences`
(`api_key_entries`) by `Services/ApiKeyStore.cs`, and the secret value never appears in this class at
all — it lives in `SecureStorage` under `apikey_{Id}`. Hence `[JsonIgnore]` rather than `[Ignore]` on
`IsActive`: which key is active is its own preference (`active_api_key_id`), and the flag is
recomputed at display time in `ModelSettingsView`. Persisting it inside the blob would create a
second source of truth that could disagree.

`Id` is a `Guid` string, not an auto-increment int, because it has to be generated client-side to
name the `SecureStorage` entry before anything is saved.
