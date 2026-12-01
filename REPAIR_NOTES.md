# Release Notes — SQL Server Vector Search + Live AI Provider Integration

This release keeps the working .NET 8 WPF application and adds the production integration path. The default mode remains `Demo` so the UI can launch without exposing credentials or silently depending on a server.

## Implemented production path

1. **Embedding adapters**
   - Ollama `POST /api/embed` (default `nomic-embed-text`, 768 dimensions).
   - OpenAI `POST /embeddings` (default `text-embedding-3-small`, explicitly requests 768 dimensions).
2. **SQL Server 2025 vector search**
   - `dbo.CourseChunks.Embedding` uses `VECTOR(768)` with float32 values.
   - Startup diagnostics read SQL Server's vector column metadata and reject wrong dimensions/base types before the first search.
   - Search embeds the current query, casts the JSON vector parameter to `VECTOR(768)`, applies an optional exact CourseCode filter, and ranks with `VECTOR_DISTANCE('cosine', Embedding, @QueryEmbedding)`.
   - Relevance shown in the UI is `max(0, 1 - cosineDistance)` on a 0–1 scale. It is not a probability.
   - The implementation uses exact vector-distance ranking and does not rely on the SQL Server 2025 preview approximate vector index.
3. **Chat adapters**
   - Ollama `POST /api/chat` and OpenAI `POST /chat/completions`.
   - The RAG request receives only the current turn's retrieved chunks. Appended citations are generated from the exact database rows, not model-generated source IDs.
   - Non-RAG requests receive no retrieved chunks, no course citations and no prior evidence-grounded assistant message content.
   - Conversation history is passed to the chat provider for follow-up turns.
4. **Ingestion and diagnostics**
   - `AcademicAssistant.Ingestion` checks SQL Server version, tests native VECTOR_DISTANCE, checks table existence, tests the configured embedding/chat endpoints and imports source-reviewed JSONL chunks.
   - `--check` supports first-time setup with an empty corpus; `--check-corpus` requires data indexed with the currently configured embedding provider/model/dimension.
   - Schema diagnostics verify required columns, `VECTOR` type, configured dimensions and float32 base type.
   - The bundled JSONL row is a schema placeholder and is rejected by the importer until replaced by actual reviewed course material.
5. **Configuration and secrets**
   - Production mode is selected with `Mode=Production` or `ACADEMICASSISTANT_MODE=Production`.
   - Connection strings and keys are read from environment variables. `OPENAI_API_KEY` is a fallback for both OpenAI API key settings.
   - No credentials are included in this archive.
6. **Evaluation**
   - The Evaluation runner uses eight checks against whichever adapters are currently selected. Live checks depend on real corpus coverage; unsupported topic tests may require updates if the team changes the corpus/query set.

## Preserved local fixes

- Search requests clear previous results and guard cancelled/stale responses.
- Demo topic matching, course filtering and insufficient-evidence behaviour remain deterministic and testable.
- Source Details uses the same record metadata as the selected search result.
- Top-K remains 3 / 5 / 10 and uses the rounded modern ComboBox style.
- Agent chat tracks RAG mode for each turn and uses topic-aware follow-up context.
- RAG Comparison clears stale outputs when a new run starts or fails.
- Grade Calculator handles zero remaining weight as N/A, with a fixed final grade/target explanation.

## Validation boundaries

- The previous NET8 release was successfully built and its 7 Grade Calculator / 13 Search-Answer console checks passed on the user's Windows SDK 8.0.423 machine.
- The current source adds an Infrastructure project, SqlClient dependency, live provider adapters, ingestion utility and mocked HTTP contract tests. The current execution environment has no .NET SDK or Windows WPF runtime, so this specific updated package has not been built here.
- Mocked provider contract tests do not prove that a user's SQL server, Ollama installation or OpenAI account is reachable. Run `scripts/verify.ps1`, then configure Production and run the integration tool's `--check`, import real course records, and run `--check-corpus` on the target Windows environment.
- No SQL endpoint, connection string, real course corpus or AI credentials were provided in this conversation. Therefore this release implements the complete connection path but cannot truthfully claim an end-to-end live connection until those external resources are configured.
