# Nox

## Vue d'ensemble

**Nox** is a personal .NET MAUI chat companion app (desktop + mobile, single codebase) that talks
to OpenAI's Responses API. Target frameworks: `net10.0-windows10.0.19041.0` (primary dev/test
platform), plus `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst`.

## Commandes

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

## Convention générale

- **No DI container** — `MainPage` uses the shared `ChatDatabase.Shared`, constructs `OpenAiService`
  per send, and calls the static `ApiKeyStore`/`SettingsKeys` classes.
- **Never remove the output-path redirect or the `DefaultItemExcludes` line in
  `Directory.Build.props`** — together they are the only thing keeping the Android build working
  inside a OneDrive folder. Details in [docs/android.md](docs/android.md).
- **Adding a `PackageReference` requires an explicit Android restore**
  (`dotnet build -t:Restore -f net10.0-android …`) before the Android build sees it.
- **Read the folder's own `CLAUDE.md` before working in it** (see below) — each carries the
  reasoning the code alone doesn't show, and points to the matching long-form file in `docs/`.

## Structure du projet

```
Views/      UI only — MainPage (chat + sidebar) and the five Settings ContentViews
Models/     plain data — ChatMessage, Conversation, ApiKeyEntry, KnowledgeDocument, DocumentChunk, Contact
Data/       ChatDatabase — SQLite persistence (sqlite-net-pcl)
Services/   business logic, no UI dependencies
  Tools/    tool-calling (ITool, ToolRegistry, ToolArguments) — wired into OpenAiService
  Rag/      retrieval (TextChunker, EmbeddingService, VectorMath, KnowledgeBase)
docs/       long-form walkthroughs, linked from the folder CLAUDE.md files
```

| Folder guide | Covers |
|---|---|
| [Views/CLAUDE.md](Views/CLAUDE.md) | the Settings popup overlay, dialogs, UI refresh; points to `docs/ui-rendering.md` |
| [Models/CLAUDE.md](Models/CLAUDE.md) | the `[Ignore]` rule, adding a property without a migration, why `ChatMessage` notifies |
| [Data/CLAUDE.md](Data/CLAUDE.md) | conversations & persistence, the `ChatDatabase` singleton, what "clear history" deletes |
| [Services/CLAUDE.md](Services/CLAUDE.md) | live-read settings, `AppEvents`, streaming replies, OpenAI SDK usage |
| [Services/Tools/CLAUDE.md](Services/Tools/CLAUDE.md) | tool-calling flow & safety boundaries; points to `docs/tool-calling.md` |
| [Services/Rag/CLAUDE.md](Services/Rag/CLAUDE.md) | retrieval; points to `docs/rag.md` |
| [docs/android.md](docs/android.md) | the Android target, `Directory.Build.props`, adding a NuGet package |

## Multi-key API key storage

Nox supports multiple named OpenAI API keys with one marked active. Design split: key **metadata**
(id + label) is a JSON blob in `Preferences` (`Services/ApiKeyStore.cs`), while each key's **secret
value** is stored individually in `SecureStorage` under `apikey_{id}`.
`MainPage.EnsureApiKeyExistsAsync` also migrates a legacy single-key value (old `openai_api_key`
`SecureStorage` entry from before multi-key support existed) into this store on first run.