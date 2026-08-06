# Services/Tools/

Read [../../docs/tool-calling.md](../../docs/tool-calling.md) before writing or changing an `ITool`
or touching the agentic loop in `OpenAiService` (long walkthrough, in French).

## Tool-calling flow & safety boundaries

`OpenAiService` registers the function tools (`SendEmailTool`, `GetWeatherTool`, `SendSmsTool`,
`SearchKnowledgeTool`, `SaveKnowledgeTool`, `UpdateKnowledgeTool`) plus the native web-search tool,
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

The retrieval tool (`SearchKnowledgeTool`) is where the RAG feature plugs in — see
[../../docs/rag.md](../../docs/rag.md).
