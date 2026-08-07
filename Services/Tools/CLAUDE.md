# Services/Tools/

Read [../../docs/tool-calling.md](../../docs/tool-calling.md) before writing or changing an `ITool`
or touching the agentic loop in `OpenAiService` (long walkthrough, in French).

## Tool-calling flow & safety boundaries

`OpenAiService` registers the function tools (`SendEmailTool`, `GetWeatherTool`, `GetLocationTool`,
`SendSmsTool`, `SendWhatsAppTool`, `SearchContactsTool`, `SaveContactTool`, `SearchKnowledgeTool`,
`SaveKnowledgeTool`, `UpdateKnowledgeTool`) plus the native web-search tool,
then runs a bounded loop: send request → execute any `FunctionCallResponseItem`s via `ToolRegistry`
→ feed results back, repeat. Three guards matter:

- **`MaxToolIterations` (OpenAiService)** caps the loop (currently 5). Without it, a model that
  keeps re-calling a tool would loop forever and burn paid API calls. On hitting the cap, the tools
  are cleared and one final tool-less request is made so the user always gets an answer.
- **`ToolRegistry.ExecuteAsync` is the error boundary.** It wraps each tool call in try/catch and
  returns the error *as text to the model* (never throws), so a single bad tool call can't abort the
  whole conversation turn.
- **`ToolArguments`** wraps JSON argument parsing so a missing/mistyped field from the model returns
  an empty string instead of throwing `KeyNotFoundException`. Tools do their own required-field
  validation on top (e.g. `SendEmailTool` refuses an empty `to`).

## `SendWhatsAppTool` opens WhatsApp, it does not send

WhatsApp has no API for free-form messages to arbitrary contacts — Meta's Cloud API needs a
Business account and only allows free text within 24h of the recipient writing first. So the tool
launches a `whatsapp://send?phone=…&text=…` deep link instead: WhatsApp opens with everything
pre-filled and the user taps send. Two consequences baked into the code:

- The tool **cannot confirm delivery**, and its `Description` tells the model so explicitly —
  without that line the model announces "message envoyé !" when nothing has been sent.
- **No confirmation dialog**, unlike `SendSmsTool`. An SMS really does leave on its own and needs a
  guard; here WhatsApp's own send button *is* the guard.

Android 11+ hides other apps by default, so `Platforms/Android/AndroidManifest.xml` needs the
`com.whatsapp` package + `whatsapp` scheme `<queries>` entries or the launch fails as if WhatsApp
weren't installed.

Two links are tried in order — `whatsapp://send` (native app), then `https://wa.me/` (browser →
WhatsApp Web) — rather than probing for the app first: "is WhatsApp installed?" has a different
answer per platform (Android package visibility, Windows registry), and try-then-fall-back gets
there without per-OS code. `TryOpenAsync` swallows the exception because Android throws
`ActivityNotFoundException` where Windows merely returns `false`.

## Location: `get_location`, and `get_weather` without a city

Both go through `LocationService` (see [../CLAUDE.md](../CLAUDE.md)) — the tools hold no permission
or geocoding logic of their own. `get_weather`'s `location` parameter is **optional**: omitted, it
uses the device position; given, it geocodes the city name. The two paths meet at the same forecast
call, and only the first can fail for a non-network reason.

`GetLocationTool`'s description ends with "ne réessaie pas l'outil". Without it the model retries in
a loop after a refusal, though no further call can succeed until the user changes a system setting.

## The contact tools

`SearchContactsTool` / `SaveContactTool` read and write the `Contact` table so the user can say
"écris à Marie" instead of dictating an address. Both mirror the knowledge-base pair, and three
details carry the reasoning:

- `SearchContactsTool` reports empty fields as *"non renseigné"* instead of omitting the line, and
  its description forbids inventing coordinates. Without that, a miss makes the model produce a
  plausible phone number and the message goes to a stranger.
- `SaveContactTool` **only overwrites the fields it was given** — the model rarely resends the whole
  record, so taking its empty fields literally would wipe an email while fixing a phone number.
- Creating a contact whose name *or nickname* already exists is refused (unless `force`), the same
  duplicate guard as `save_knowledge`, for the same reason: two "Marie" rows and no way to tell
  which is current. The manual form in `ContactsSettingsView` only *warns* instead of refusing —
  there the user picked the name themselves and knows better than we do.

There is no delete tool: removing a contact stays manual, in Réglages → Contacts.

The retrieval tool (`SearchKnowledgeTool`) is where the RAG feature plugs in — see
[../../docs/rag.md](../../docs/rag.md).
