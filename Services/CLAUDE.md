# Services/

Business logic, no UI dependencies. Sub-areas have their own files:
`Tools/CLAUDE.md` (tool-calling), `Rag/CLAUDE.md` (retrieval).

## Settings are read live, never cached

`OpenAiService.SendMessageAsync` reads the model, system prompt, tone, and API key **fresh from
`Preferences`/`ApiKeyStore` on every call** instead of holding them as constructor state. A new
`OpenAiService` is constructed per send in `MainPage.OnSendClicked`. This is deliberate: the
Settings popup can change the active API key, model, or prompt at any moment, and there is no
lifecycle event (no separate window/page to navigate back from) that would otherwise trigger a
refresh.

## Cross-component refresh via `AppEvents`

Since the Settings views are not modal pages, `MainPage` never gets an `OnAppearing`/navigation-return
callback when a setting changes. Instead, `AppEvents.cs` exposes static events that a settings view
raises after mutating state, and `MainPage` subscribes to in its constructor to refresh the
sidebar/conversation list immediately.

Only `HistoryCleared` currently has a subscriber. `DisplayNameChanged` is still raised by
`UserSettingsView` but **nothing listens to it** since the sidebar stopped showing the user's name
(the `+ Nouvelle discussion` button took that slot). `SettingsKeys.DisplayName` is therefore stored
and editable but displayed nowhere — either wire it back into a UI element or drop the setting, the
event, and the Réglages → Utilisateur field together.

## `DialogService`

`ContentView` has no `DisplayAlert`/`DisplayPromptAsync`, so all dialogs raised from the Settings
views go through `DialogService.cs`, which resolves the current page via
`Application.Current.Windows[0].Page` and calls the alert/prompt APIs on it.

## Streaming replies

Requests go through **`CreateResponseStreamingAsync`**, so the answer arrives token by token.
`SendMessageAsync` returns an **`AssistantReply`** (text + the list of tools used), not a bare
`string`, and takes an optional `IProgress<ReplyUpdate>` that drives the waiting bubble. Each
`ReplyUpdate` carries the *complete* state so far (all text, all steps), never just the new chunk —
so the display has nothing to assemble and late or repeated notifications are harmless. The returned
list is the authoritative one: `Progress<T>.Report` merely *queues* its callback on the UI thread, so
a step reported just before the method returns (typically the web search) reached the caller too late
when the caller tried to collect steps from that callback. Never make the display the source of truth
for this data. Details in [../docs/tool-calling.md](../docs/tool-calling.md) §4 step F.

The streaming update type names were verified by reflection, not guessed — the SDK doesn't document
this surface, and a guessed name previously caused a silent no-op. A throwaway console project is the
practical way to inspect it: PowerShell 5.1 runs on .NET Framework and cannot load a `net10.0`
assembly, so reflecting from the shell fails.

## OpenAI SDK usage

Uses the official `OpenAI` NuGet package's **Responses API** (`OpenAI.Responses.ResponsesClient`,
obtained via `OpenAIClient.GetResponsesClient()`), not Chat Completions. This API surface is marked
experimental by the SDK (`OPENAI001`), suppressed via `#pragma warning disable OPENAI001` at the top
of `OpenAiService.cs`. Current model IDs in use are the `gpt-5.6-*` family
(`SettingsKeys.ModelOptions`) — verify current model naming against OpenAI's docs before assuming an
ID is valid, since these change over time.

The RAG feature uses a second client from the same package: `OpenAI.Embeddings.EmbeddingClient` via
`OpenAIClient.GetEmbeddingClient(model)` (`Rag/EmbeddingService.cs`). That surface is **not**
experimental, so it needs no `#pragma`. The embedding model is `text-embedding-3-small`, a stable ID
unrelated to the chat model naming above.
