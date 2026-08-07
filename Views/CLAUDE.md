# Views/

UI only — `MainPage` (chat + sidebar) and the five Settings `ContentView`s.

Read [../docs/ui-rendering.md](../docs/ui-rendering.md) for `MarkdownView`, the message bubble
templates, the waiting bubble / tool-usage caption, and the 🎤 voice dictation button.

## Settings UI is an in-app popup overlay, not a page or window

`UserSettingsView.xaml`, `AppSettingsView.xaml`, `ModelSettingsView.xaml`,
`KnowledgeSettingsView.xaml`, and `ContactsSettingsView.xaml` are `ContentView`s (not
`ContentPage`s). `MainPage` hosts them inside
an overlay `Grid` (`SettingsOverlay`, dimmed background + centered `Frame`) and swaps
`SettingsContent.Content` between them for tab switching. This was previously a `TabbedPage` pushed
as a modal/separate `Window`; it was changed to an overlay so Settings renders inside the main
window instead of spawning OS-level chrome.

## Three tabs, and two screens hosted inside one of them

The tab bar is **Utilisateur, Application, Modèle**, in that order, and Settings opens on the first.
Only three tabs exist because Documents and Contacts are no longer tabs: `UserSettingsView` hosts
them from its "Mes données" section, swapping `KnowledgeSettingsView` / `ContactsSettingsView` into
a `ContentView` behind a "← Réglages" button. They are **reused unchanged** — copying their lists
and forms into the user tab would have created a second version to keep in sync. Each is
reconstructed on open (their constructors load from the DB, so this guarantees fresh content) and
`HostedContent.Content` is cleared on the way out, or the previous list and edit state reappear.

What lives where follows one line: Utilisateur = who the user is (name, mail account, their
documents and contacts), Application = the app itself (theme, stored history), Modèle = how Nox
answers (model, system prompt, API keys, personality). The personality picker sits with the model
and not the user because it is concatenated onto the system prompt in
`OpenAiService.BuildInstructions` — the two are one instruction.

The tab bar is a 3-column `Grid` (`ColumnDefinitions="*,*,*"`, `FontSize="12"`), not a
`HorizontalStackLayout` — natural-width buttons overflow the popup. The popup stays at **540 px**
even at three tabs: it is the hosted Documents/Contacts screens, with their lists and forms, that
need the room. The width lives in **two places that must agree** — `SettingsFrame.WidthRequest` in
`MainPage.xaml` and the `Math.Min(540, …)` clamp in `MainPage.OnSizeAllocated`. Change only the
first and the popup snaps back to the old width on the first resize.

## Making a settings screen scroll — header inside the list, not above it

Both hosted screens put their title, description, buttons, and counter in **`CollectionView.Header`**
rather than in a fixed row above the list. That is what makes the whole screen scroll as one block;
with a fixed header, only the list scrolled, inside a strip that shrank as the header grew.

Do **not** "fix" this by wrapping the `CollectionView` in a `ScrollView`. Deprived of an imposed
height, it stops measuring itself correctly — the classic MAUI trap. A `ScrollView` is fine where
there is no `CollectionView` inside, which is why the contact form (four fields, overflowing a
reduced window) does have one.

Because `ContentView` has no `DisplayAlert`/`DisplayPromptAsync`, all dialogs from within these
views go through `Services/DialogService.cs`.

## Refresh after a setting changes

These views are not modal pages, so `MainPage` gets no navigation-return callback. Settings views
raise static events from `Services/AppEvents.cs` after mutating state; `MainPage` subscribes in its
constructor. See [../Services/CLAUDE.md](../Services/CLAUDE.md).
