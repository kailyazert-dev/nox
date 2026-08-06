# Views/

UI only — `MainPage` (chat + sidebar) and the four Settings `ContentView`s.

Read [../docs/ui-rendering.md](../docs/ui-rendering.md) for `MarkdownView`, the message bubble
templates, the waiting bubble / tool-usage caption, and the 🎤 voice dictation button.

## Settings UI is an in-app popup overlay, not a page or window

`ModelSettingsView.xaml`, `UserSettingsView.xaml`, `AppSettingsView.xaml`, and
`KnowledgeSettingsView.xaml` are `ContentView`s (not `ContentPage`s). `MainPage` hosts them inside
an overlay `Grid` (`SettingsOverlay`, dimmed background + centered `Frame`) and swaps
`SettingsContent.Content` between them for tab switching. This was previously a `TabbedPage` pushed
as a modal/separate `Window`; it was changed to an overlay so Settings renders inside the main
window instead of spawning OS-level chrome.

The tab bar is a 4-column `Grid` (`ColumnDefinitions="*,*,*,*"`, `FontSize="12"`), not a
`HorizontalStackLayout` — at four tabs, natural-width buttons overflow the popup's 440 px. If a
fifth tab is ever added, widen the popup instead of shrinking the font: `SettingsFrame.WidthRequest`
in `MainPage.xaml` **and** the `Math.Min(440, …)` clamp in `MainPage.OnSizeAllocated` must be
changed together, or the popup snaps back to 440 on the first resize.

Because `ContentView` has no `DisplayAlert`/`DisplayPromptAsync`, all dialogs from within these
views go through `Services/DialogService.cs`.

## Refresh after a setting changes

These views are not modal pages, so `MainPage` gets no navigation-return callback. Settings views
raise static events from `Services/AppEvents.cs` after mutating state; `MainPage` subscribes in its
constructor. See [../Services/CLAUDE.md](../Services/CLAUDE.md).
