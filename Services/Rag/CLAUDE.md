# Services/Rag/

Retrieval layer: `TextChunker`, `EmbeddingService`, `VectorMath`, `KnowledgeBase`.

Read [../../docs/rag.md](../../docs/rag.md) before any task touching this folder,
`SearchKnowledgeTool`, `KnowledgeSettingsView`, or the knowledge-base tables — it carries the
reasoning the code alone doesn't show.

The knowledge-base tables (`KnowledgeDocument`, `DocumentChunk`) live in the same SQLite file as the
chat history; see [../../Data/CLAUDE.md](../../Data/CLAUDE.md). Embeddings use
`text-embedding-3-small` via `OpenAIClient.GetEmbeddingClient(model)` — that SDK surface is not
experimental, so no `#pragma` is needed.
