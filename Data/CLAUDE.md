# Data/

`ChatDatabase` — SQLite persistence (sqlite-net-pcl), file `nox_chat.db3` in
`FileSystem.AppDataDirectory`.

## Conversations & messages

`ChatDatabase` stores `Conversation` and `ChatMessage` rows; each message has a `ConversationId`
foreign key. `ChatMessage` has UI-only members marked `[Ignore]` so sqlite-net-pcl doesn't try to
persist them — the computed `Alignment`/`BubbleColor`/`TextColor`, plus the pending-bubble state
(`IsPending`, `StatusText`) that also makes the class implement `INotifyPropertyChanged`. Its
`ToolSteps` column, in contrast, **is** persisted (see
[../docs/ui-rendering.md](../docs/ui-rendering.md)); it was added to an existing table without a
migration because `CreateTableAsync` adds missing columns. A conversation's `Title` starts as
`"Nouvelle discussion"` and is auto-renamed from the first user message once sent.

## Singleton

`ChatDatabase` is a **singleton** exposed as `ChatDatabase.Shared` (private constructor). The
constructor creates the tables synchronously via `.Wait()`, so a single shared instance means that
blocking call runs only once at startup rather than every time a component needs the DB.

## Shared with the knowledge base

The same DB file also holds the RAG tables (`KnowledgeDocument`, `DocumentChunk`).
`CreateTableAsync` is non-destructive, so adding those two calls to the constructor did not require
a migration path for existing databases — and for the same reason, `KnowledgeDocument.Content` /
`UpdatedAt` were added later without one either (rows predating them simply have an empty `Content`;
see [../docs/rag.md](../docs/rag.md)).

## Contacts

The same DB file also holds the `Contact` table (added the same non-destructive way). Reads go
through `GetContactsAsync`, which returns the **whole** directory — there is deliberately no SQL
search method, because a personal address book is small and filtering in C# avoids depending on
SQLite's `LIKE` semantics for case and accents. `FindContactAsync` is `async`/`await` rather than a
returned task for the same reason as `FindDocumentAsync`: sqlite-net does not annotate
`FirstOrDefaultAsync` as nullable, and awaiting converts the type.

`ClearAllDataAsync` ("Effacer tout l'historique") deletes conversations and messages **only** — it
deliberately leaves the knowledge base *and the contacts* alone, since wiping chat history shouldn't
destroy ingested documents or the address book. Deleting those goes through `DeleteDocumentAsync` /
`DeleteContactAsync`, one row at a time.
