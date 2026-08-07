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

## `PhoneNumber` — France is an assumption, and a deliberate one

`PhoneNumber.ToInternational` turns `06 12 34 56 78` into `+33612345678`, because WhatsApp only
accepts international numbers while people naturally type the national form. Called from the three
places a number enters the app: the Contacts form (`ContactsSettingsView`), `SaveContactTool`, and
`SendWhatsAppTool`.

Defaulting to `+33` is a real assumption — Nox is a single-user personal app — and it is applied
**only to recognisably national forms**. Anything already international (leading `+` or `00`) is
merely stripped of spacing, and an unrecognised shape is returned **unchanged**, which is what the
guard in `SendWhatsAppTool` tests: no leading `+` after conversion means "refuse and ask", because
guessing there would open a chat with a stranger.

The form normalises **on save, not on keystroke** (that would move the caret on every character) and
writes the result back into the field, so the conversion is visible rather than a surprise later.

## `LocationService` — an unavailable position is a normal case

`TryGetCurrentAsync` returns `(UserLocation?, string? Error)` and **never throws**: a refused
permission, a disabled GPS or an indoor device are expected outcomes, not failures, and must not
abort a conversation turn. The error string is written in French because it goes straight to the
model as a tool result.

Three details that are easy to get wrong:

- The permission request runs on the **main thread** (`MainThread.InvokeOnMainThreadAsync`). It
  shows a system dialog and needs the current activity, while tools execute on a background thread.
- It falls back to `GetLastKnownLocationAsync` when the live read returns nothing. A cold GPS gives
  nothing for tens of seconds; a slightly stale position beats a failure for a use like the weather.
- **Reverse geocoding is caught separately** from everything else. `Geocoding` is a distinct service
  that some platforms don't provide, and not knowing the city name must not lose the coordinates —
  which are what the weather actually needs.

Permissions are declared per platform: `ACCESS_COARSE_LOCATION` + `ACCESS_FINE_LOCATION` in
`Platforms/Android/AndroidManifest.xml`, `<DeviceCapability Name="location" />` in
`Platforms/Windows/Package.appxmanifest`. Windows has no per-app prompt — access follows the system
Privacy setting, so a refusal there surfaces as an error rather than a dialog.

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
