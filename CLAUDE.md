# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

**Nox** is a personal .NET MAUI chat companion app (desktop + mobile, single codebase) that talks
to OpenAI's Responses API. Target frameworks: `net10.0-windows10.0.19041.0` (primary dev/test
platform), plus `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst`.

## Detailed docs — read on demand

This file covers what applies to every session. Read the matching file below **before** starting a
task in its area; each one carries the reasoning that the code alone doesn't show.

| File | Read it when the task involves |
|---|---|
| [docs/android.md](docs/android.md) | the Android target, `Directory.Build.props`, or adding a NuGet package |
| [docs/rag.md](docs/rag.md) | `Services/Rag/`, `SearchKnowledgeTool`, `KnowledgeSettingsView`, the knowledge-base tables |
| [docs/tool-calling.md](docs/tool-calling.md) | writing or changing an `ITool`, or the agentic loop in `OpenAiService` (long walkthrough, in French) |
| [docs/ui-rendering.md](docs/ui-rendering.md) | `MarkdownView`, message bubble templates, the waiting bubble / tool-usage caption, the 🎤 voice dictation button |

Two rules from those files apply repo-wide, so they are repeated here:

- **Never remove the output-path redirect or the `DefaultItemExcludes` line in
  `Directory.Build.props`** — together they are the only thing keeping the Android build working
  inside a OneDrive folder. Details in [docs/android.md](docs/android.md).
- **Adding a `PackageReference` requires an explicit Android restore**
  (`dotnet build -t:Restore -f net10.0-android …`) before the Android build sees it.

## Build & run

Always kill a running instance before rebuilding on Windows — the build copies `Nox.exe` and fails
with a file-lock error (MSB3027) if the app is still open:

```powershell
Get-Process Nox -ErrorAction SilentlyContinue | Stop-Process -Force
```

Build (Windows target — this is the one actually used during development):
```powershell
dotnet build -f net10.0-windows10.0.19041.0
```

Run without a separate launch step:
```powershell
dotnet run --project . -f net10.0-windows10.0.19041.0
```

Run the already-built exe directly:
```
bin\Debug\net10.0-windows10.0.19041.0\win-x64\Nox.exe
```

There is no test project and no lint step configured in this repo.
For the Android build and phone deploy, see [docs/android.md](docs/android.md).

## Architecture

```
Views/      UI only — MainPage (chat + sidebar) and the four Settings ContentViews
Models/     plain data — ChatMessage, Conversation, ApiKeyEntry, KnowledgeDocument, DocumentChunk
Data/       ChatDatabase — SQLite persistence (sqlite-net-pcl)
Services/   business logic, no UI dependencies
  Tools/    tool-calling (ITool, ToolRegistry, ToolArguments) — wired into OpenAiService
  Rag/      retrieval (TextChunker, EmbeddingService, VectorMath, KnowledgeBase)
```

There is no DI container — `MainPage` uses the shared `ChatDatabase.Shared`, constructs
`OpenAiService` per send, and calls the static `ApiKeyStore`/`SettingsKeys` classes.

### Settings are read live, never cached

`OpenAiService.SendMessageAsync` reads the model, system prompt, tone, and API key **fresh from
`Preferences`/`ApiKeyStore` on every call** instead of holding them as constructor state. A new
`OpenAiService` is constructed per send in `MainPage.OnSendClicked`. This is deliberate: the
Settings popup can change the active API key, model, or prompt at any moment, and there is no
lifecycle event (no separate window/page to navigate back from) that would otherwise trigger a
refresh.

### Settings UI is an in-app popup overlay, not a page or window

`Views/ModelSettingsView.xaml`, `UserSettingsView.xaml`, `AppSettingsView.xaml`, and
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
views go through `Services/DialogService.cs`, which resolves the current page via
`Application.Current.Windows[0].Page` and calls the alert/prompt APIs on it.

### Cross-component refresh via `AppEvents`

Since the Settings views are not modal pages, `MainPage` never gets an `OnAppearing`/navigation-return
callback when a setting changes. Instead, `Services/AppEvents.cs` exposes static events that a
settings view raises after mutating state, and `MainPage` subscribes to in its constructor to refresh
the sidebar/conversation list immediately.

Only `HistoryCleared` currently has a subscriber. `DisplayNameChanged` is still raised by
`UserSettingsView` but **nothing listens to it** since the sidebar stopped showing the user's name
(the `+ Nouvelle discussion` button took that slot). `SettingsKeys.DisplayName` is therefore stored
and editable but displayed nowhere — either wire it back into a UI element or drop the setting, the
event, and the Réglages → Utilisateur field together.

### Multi-key API key storage (`ApiKeyStore`)

Nox supports multiple named OpenAI API keys with one marked active. Design split: key **metadata**
(id + label) is a JSON blob in `Preferences` (`Services/ApiKeyStore.cs`), while each key's **secret
value** is stored individually in `SecureStorage` under `apikey_{id}`.
`MainPage.EnsureApiKeyExistsAsync` also migrates a legacy single-key value (old `openai_api_key`
`SecureStorage` entry from before multi-key support existed) into this store on first run.

### Conversations & persistence

`ChatDatabase` (SQLite, file `nox_chat.db3` in `FileSystem.AppDataDirectory`) stores `Conversation`
and `ChatMessage` rows; each message has a `ConversationId` foreign key. `ChatMessage` has UI-only
members marked `[Ignore]` so sqlite-net-pcl doesn't try to persist them — the computed
`Alignment`/`BubbleColor`/`TextColor`, plus the pending-bubble state (`IsPending`, `StatusText`) that
also makes the class implement `INotifyPropertyChanged`. Its `ToolSteps` column, in contrast, **is**
persisted (see [docs/ui-rendering.md](docs/ui-rendering.md)); it was added to an existing table
without a migration because `CreateTableAsync` adds missing columns. A conversation's `Title` starts
as `"Nouvelle discussion"` and is auto-renamed from the first user message once sent.

`ChatDatabase` is a **singleton** exposed as `ChatDatabase.Shared` (private constructor). The
constructor creates the tables synchronously via `.Wait()`, so a single shared instance means that
blocking call runs only once at startup rather than every time a component needs the DB.

The same DB file also holds the RAG tables (`KnowledgeDocument`, `DocumentChunk`).
`CreateTableAsync` is non-destructive, so adding those two calls to the constructor did not require
a migration path for existing databases — and for the same reason, `KnowledgeDocument.Content` /
`UpdatedAt` were added later without one either (rows predating them simply have an empty `Content`;
see [docs/rag.md](docs/rag.md)). Note that `ClearAllDataAsync` ("Effacer tout l'historique")
deletes conversations and messages **only** — it deliberately leaves the knowledge base alone, since
wiping chat history shouldn't destroy ingested documents. Deleting those goes through
`DeleteDocumentAsync`, per document.

### Tool-calling flow & safety boundaries

`OpenAiService` registers the function tools (`SendEmailTool`, `GetWeatherTool`, `SendSmsTool`,
`SearchKnowledgeTool`, `SaveKnowledgeTool`, `UpdateKnowledgeTool`) plus the native web-search tool, then runs a bounded loop: send request →
execute any `FunctionCallResponseItem`s via `ToolRegistry` → feed results back, repeat. Two guards
matter:

- **`MaxToolIterations` (OpenAiService)** caps the loop (currently 5). Without it, a model that
  keeps re-calling a tool would loop forever and burn paid API calls. On hitting the cap, the tools
  are cleared and one final tool-less request is made so the user always gets an answer.
- **`ToolRegistry.ExecuteAsync` is the error boundary.** It wraps each tool call in try/catch and
  returns the error *as text to the model* (never throws), so a single bad tool call can't abort the
  whole conversation turn.
- **`ToolArguments`** wraps JSON argument parsing so a missing/mistyped field from the model returns
  an empty string instead of throwing `KeyNotFoundException`. Tools do their own required-field
  validation on top (e.g. `SendEmailTool` refuses an empty `to`).

The retrieval tool (`SearchKnowledgeTool`) is where the RAG feature plugs in — see
[docs/rag.md](docs/rag.md).

Requests go through **`CreateResponseStreamingAsync`**, so the answer arrives token by token.
`SendMessageAsync` returns an **`AssistantReply`** (text + the list of tools used), not a bare
`string`, and takes an optional `IProgress<ReplyUpdate>` that drives the waiting bubble. Each
`ReplyUpdate` carries the *complete* state so far (all text, all steps), never just the new chunk —
so the display has nothing to assemble and late or repeated notifications are harmless. The returned
list is the authoritative one: `Progress<T>.Report` merely *queues* its callback on the UI thread, so
a step reported just before the method returns (typically the web search) reached the caller too late
when the caller tried to collect steps from that callback. Never make the display the source of truth
for this data. Details in [docs/tool-calling.md](docs/tool-calling.md) §4 step F.

The streaming update type names were verified by reflection, not guessed — the SDK doesn't document
this surface, and a guessed name previously caused a silent no-op. A throwaway console project is the
practical way to inspect it: PowerShell 5.1 runs on .NET Framework and cannot load a `net10.0`
assembly, so reflecting from the shell fails.

### OpenAI SDK usage

Uses the official `OpenAI` NuGet package's **Responses API** (`OpenAI.Responses.ResponsesClient`,
obtained via `OpenAIClient.GetResponsesClient()`), not Chat Completions. This API surface is marked
experimental by the SDK (`OPENAI001`), suppressed via `#pragma warning disable OPENAI001` at the top
of `OpenAiService.cs`. Current model IDs in use are the `gpt-5.6-*` family
(`SettingsKeys.ModelOptions`) — verify current model naming against OpenAI's docs before assuming an
ID is valid, since these change over time.

The RAG feature uses a second client from the same package: `OpenAI.Embeddings.EmbeddingClient` via
`OpenAIClient.GetEmbeddingClient(model)` (`EmbeddingService`). That surface is **not** experimental,
so it needs no `#pragma`. The embedding model is `text-embedding-3-small`, a stable ID unrelated to
the chat model naming above.
