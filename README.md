# COMP212 – Intelligent Student Academic Assistant

## Lianghan Jiang — WPF Frontend, RAG Comparison & Evaluation Lead

This is the .NET 10 WPF/MVVM desktop application and integration layer for the COMP212 group project. The UI includes Overview, Course Search, RAG Comparison, Agent Chat, Grade Calculator and an executable Evaluation runner.

> **Important:** The ZIP is shipped in `Demo` mode so it starts without credentials. The Production adapters are implemented, but live operation requires a reachable SQL Server 2025 instance, a real source-reviewed course corpus, and a running Ollama model or valid OpenAI API key. Do not describe the bundled example JSONL row or demo answers as real course evidence or live AI output.

## What is implemented

- **Agent Framework integration:** In Production mode, WPF enables the Agent Framework when the configured chat provider is Ollama. The agent can use course-search, grade-calculation, and learning-resource tools. With OpenAI chat, WPF uses the standard production answer service. The ingestion CLI also provides an `--agent` command.

- **SQL Server vector search:** query embedding → `VECTOR(768)` parameter → `VECTOR_DISTANCE('cosine', ...)` exact search → course filter / Top-K / source metadata. The SQL uses parameterized values and filters rows to the currently selected embedding model.
- **Embedding providers:** Ollama (`nomic-embed-text`) and OpenAI (`text-embedding-3-small` with 768 output dimensions).
- **Chat providers:** Ollama (`qwen2.5:7b`) and OpenAI (`gpt-4o-mini`) through non-streaming chat APIs.
- **RAG / non-RAG isolation:** retrieved chunks are sent only when RAG is enabled. Non-RAG calls receive an empty evidence list, omit prior evidence-grounded assistant messages from model history, and return no course citations.
- **Grounded citations:** source citations are generated from the exact retrieved database rows; the LLM is not allowed to invent source IDs.
- **Ingestion utility:** JSON Lines corpus importer creates embeddings with the configured provider and upserts records into SQL Server.
- **Health check:** validates SQL Server 2025 version, executes `VECTOR_DISTANCE`, checks the required table columns and exact configured vector dimensions/float32 schema, reports corpus/model counts, then tests embedding and chat endpoints. Use `--check-corpus` after ingestion to require records that match the currently configured embedding model.
- **Evaluation:** eight runtime checks for retrieval relevance, positive-result course filtering, Top-K, abstention, citation traceability, RAG/non-RAG isolation, query refresh and contextual multi-turn follow-up.

## Requirements

- Windows 10/11 x64 for the WPF desktop application.
- .NET 10 SDK (the solution targets `net10.0` and `net10.0-windows`).
- SQL Server 2025 (17.x) with native `VECTOR` and `VECTOR_DISTANCE` support.
- Either:
  - **Local option:** Ollama running on the same Windows machine, with `nomic-embed-text` and `qwen2.5:7b` pulled; or
  - **Hosted option:** an OpenAI API key with access to `text-embedding-3-small` and `gpt-4o-mini`.
- Real course source files/chunks reviewed by the group. The bundled `data/course-chunks.example.jsonl` is intentionally a placeholder and is rejected by the ingestion tool.

## 1. Start SQL Server 2025

Use a SQL Server 2025 (17.x) x64 instance. It may be installed locally or hosted on another reachable x64 machine. A Microsoft SQL Server 2025 Developer container compose file is included for supported x86-64 Docker hosts:

```powershell
Copy-Item .\docker\.env.example .\docker\.env
# Edit .\docker\.env and set a strong local MSSQL_SA_PASSWORD.
docker compose --env-file .\docker\.env -f .\docker\docker-compose.sqlserver2025.yml up -d
```

For containerized SQL Server, Microsoft's documented Linux container images support Intel/AMD x86-64 hosts; ARM/translation environments aren't a supported assumption. If Windows is running in an ARM VM on Apple Silicon, use a separate supported x64 SQL Server 2025 host or a SQL Server 2025 service reachable over the network rather than assuming the SQL container will run inside that VM.

Connect to the SQL Server instance in SSMS or another SQL client, select `master`, and execute:

```text
database/001_create_course_chunks.sql
```

This creates the `AcademicAssistant` database and the `dbo.CourseChunks` table with `Embedding VECTOR(768)`. Then optionally run `database/002_verify_vector_support.sql`.

For local development only, a typical SQL-auth connection string looks like:

```text
Server=localhost,1433;Database=AcademicAssistant;User ID=sa;Password=<your-local-password>;Encrypt=True;TrustServerCertificate=True;
```

If SQL Server is installed on the same Windows machine and Windows authentication is configured, use an Integrated Security connection string instead. For a shared or production server, create a least-privilege application login and use a trusted TLS certificate; `TrustServerCertificate=True` is shown only as a local development convenience.

## 2. Start the AI providers

### Option A — Ollama (local, no API key)

Install Ollama for Windows, keep its service running, then run:

```powershell
ollama pull nomic-embed-text
ollama pull qwen2.5:7b
```

The default endpoints in `appsettings.json` are `http://localhost:11434`. The app uses `/api/embed` for document/query vectors and `/api/chat` for chat completions.

### Option B — OpenAI (hosted)

Use an API key with access to the configured models. The app requests `text-embedding-3-small` with `dimensions: 768`, matching the SQL table, and uses `gpt-4o-mini` for chat. The key is read from environment variables and must not be committed to source control.

## 3. Configure Production mode

Edit the solution-root `appsettings.json` before building/running. Set `Mode` to `Production` and configure the SQL connection string. To use the default local Ollama setup, the Embeddings and Chat sections can remain as shipped.

Example Production setup for Ollama:

```json
{
  "Mode": "Production",
  "SqlServer": {
    "ConnectionString": "Server=localhost,1433;Database=AcademicAssistant;User ID=sa;Password=<your-local-password>;Encrypt=True;TrustServerCertificate=True;",
    "CommandTimeoutSeconds": 45
  },
  "Embeddings": {
    "Provider": "Ollama",
    "BaseUrl": "http://localhost:11434",
    "Model": "nomic-embed-text",
    "ApiKey": "",
    "Dimensions": 768,
    "TimeoutSeconds": 90
  },
  "Chat": {
    "Provider": "Ollama",
    "BaseUrl": "http://localhost:11434",
    "Model": "qwen2.5:7b",
    "ApiKey": "",
    "Temperature": 0.2,
    "TimeoutSeconds": 180,
    "MaximumHistoryMessages": 12
  },
  "Search": {
    "MinimumNormalizedSimilarity": 0.55,
    "MaximumTopK": 20
  }
}
```

For OpenAI, change both providers to `OpenAI`, set BaseUrl to `https://api.openai.com/v1`, and keep the embedding dimension at 768. Do not put the API key in appsettings. In PowerShell, set the key and launch the app from the same terminal:

```powershell
$env:OPENAI_API_KEY = '<your-api-key>'
$env:ACADEMICASSISTANT_MODE = 'Production'
$env:ACADEMICASSISTANT_SQL_CONNECTION_STRING = 'Server=<sql-host>;Database=AcademicAssistant;User ID=<app-user>;Password=<password>;Encrypt=True;TrustServerCertificate=True;'
$env:ACADEMICASSISTANT_EMBEDDINGS_PROVIDER = 'OpenAI'
$env:ACADEMICASSISTANT_CHAT_PROVIDER = 'OpenAI'
$env:ACADEMICASSISTANT_EMBEDDINGS_BASE_URL = 'https://api.openai.com/v1'
$env:ACADEMICASSISTANT_CHAT_BASE_URL = 'https://api.openai.com/v1'
$env:ACADEMICASSISTANT_EMBEDDINGS_MODEL = 'text-embedding-3-small'
$env:ACADEMICASSISTANT_CHAT_MODEL = 'gpt-4o-mini'
# OPENAI_API_KEY is used as a fallback for both provider API key fields.
```

Environment variables override appsettings. Supported variables are `ACADEMICASSISTANT_MODE`, `ACADEMICASSISTANT_SQL_CONNECTION_STRING`, `ACADEMICASSISTANT_EMBEDDINGS_PROVIDER`, `ACADEMICASSISTANT_EMBEDDINGS_BASE_URL`, `ACADEMICASSISTANT_EMBEDDINGS_MODEL`, `ACADEMICASSISTANT_EMBEDDINGS_API_KEY`, `ACADEMICASSISTANT_CHAT_PROVIDER`, `ACADEMICASSISTANT_CHAT_BASE_URL`, `ACADEMICASSISTANT_CHAT_MODEL`, `ACADEMICASSISTANT_CHAT_API_KEY`, `ACADEMICASSISTANT_VECTOR_DIMENSIONS`, and `ACADEMICASSISTANT_MINIMUM_SIMILARITY`. `OPENAI_API_KEY` is a fallback for the two OpenAI key fields.

**All embeddings stored in a corpus must use the same provider/model/dimension identity as the query embedding configuration.** If you change embedding provider, model or dimension, re-embed and re-import the entire corpus. This solution currently fixes the shipped SQL schema at 768 dimensions; configuration validation rejects any other dimension so the SQL and API cannot silently disagree.

## 4. Prepare and import the real course corpus

The importer expects one JSON object per line with these fields:

```json
{"recordId":"COMP212-W06-LINQ-001","courseCode":"COMP212","sourceTitle":"Week 6 - LINQ Lecture Notes","category":"Lecture","weekNumber":6,"source":"Week 6 lecture notes, section 2.1","content":"A reviewed, source-grounded chunk of course text..."}
```

Replace the values with real content from the group's course documents. Keep each chunk focused (for example, one subsection or one coherent concept), preserve the exact source/page/section, and use stable unique `recordId` values. The proposal calls for a corpus of at least 120 records; this ZIP does not invent or fabricate those records. Do not ingest the bundled `data/course-chunks.example.jsonl`; it is a schema example, not evidence.

From the solution root, with Production settings/environment variables loaded:

```powershell
# First verify SQL Server 2025, native VECTOR_DISTANCE, schema and provider endpoints.
dotnet run --project .\tools\AcademicAssistant.Ingestion\AcademicAssistant.Ingestion.csproj -c Release -- --check

# Index the real JSONL corpus (each chunk is embedded and upserted).
dotnet run --project .\tools\AcademicAssistant.Ingestion\AcademicAssistant.Ingestion.csproj -c Release -- --ingest .\data\course-chunks.jsonl

# Confirm the imported corpus uses the configured embedding model.
dotnet run --project .\tools\AcademicAssistant.Ingestion\AcademicAssistant.Ingestion.csproj -c Release -- --check-corpus
```

Run `--check` before the first import; it verifies SQL Server 2025, the native vector operation, the schema and the embedding/chat endpoints. An empty table is allowed at this stage. After importing the real corpus, run `--check-corpus` to require a non-empty set of rows matching the configured embedding provider/model/dimension.

## 5. Build, test and run the WPF application

```powershell
.\scripts\verify.ps1
```

The script runs restore, Release build, Grade Calculator smoke tests, Demo logic tests, mocked HTTP provider contract tests, and the separate Agent Framework test executable. AgentTests is not listed in the solution file, so it is built and run separately.

Run the WPF application:

```powershell
dotnet run --project .\src\AcademicAssistant.WPF\AcademicAssistant.WPF.csproj -c Release
```

When Production mode is selected, the app uses SQL Server vector search and the selected live chat/embedding provider. The first search/chat request verifies those endpoints. The Evaluation page runs checks against the active services. If SQL/API endpoints are unavailable, the UI surfaces the error instead of silently falling back to sample data.

## Security and operational notes

- Never commit connection strings, SQL passwords, OpenAI keys or local `docker/.env`.
- Do not use an `sa` account in a shared/production deployment; create a least-privilege SQL login for the application.
- The application uses exact `VECTOR_DISTANCE('cosine', ...)` ranking. It does not require the SQL Server preview approximate-vector-index feature.
- Search uses a normalized positive relevance display score `max(0, 1 - cosineDistance)` and a configurable minimum threshold. The value is not a probability.
- Production Chat sends user questions and (when RAG is enabled) retrieved course chunks to the configured chat provider. Review your institution's data/privacy rules before using a hosted provider.
- The ingestion tool embeds reviewed course documents. Verify copyright, privacy, and school policy before indexing or sending course documents to an external provider.

## Solution layout

```text
COMP212.AcademicAssistant.sln
├── src/AcademicAssistant.Core/              Shared models, prompts and grade logic
├── src/AcademicAssistant.Infrastructure/     SQL Server, embedding and chat adapters
├── src/AcademicAssistant.Agent/                Agent Framework and tool implementations
├── src/AcademicAssistant.WPF/                WPF / MVVM user interface
├── tools/AcademicAssistant.Ingestion/        SQL/provider health check and JSONL ingestion
├── tests/AcademicAssistant.SmokeTests/       Grade calculator smoke tests
├── tests/AcademicAssistant.DemoLogicTests/   Offline search/answer logic tests
├── tests/AcademicAssistant.IntegrationTests/ Mocked HTTP provider contract tests
└── tests/AcademicAssistant.AgentTests/       Agent Framework tests
```

## Boundaries

The SQL, embedding and chat adapters are implemented in this solution, but they become live only after SQL Server 2025 is provisioned, the database schema is created, the real course corpus is ingested, and a configured Ollama/OpenAI provider is reachable. The local container/environment used to assemble the ZIP does not have your SQL instance, course files, Ollama service or API credentials, so an end-to-end live connection cannot be claimed from this workspace. The Windows `verify.ps1` results from your previous run establish the results of that earlier run; run the new provider contract tests and `--check` on the configured Windows environment before the Week 14 demo.
