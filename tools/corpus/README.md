# Data pipeline tools (corpus, search, benchmark)

Role: Data Pipeline & Semantic Search Lead. These tools cover the pieces the integration branch did not have:
chunking, corpus validation, a one-off search command, and a retrieval benchmark.

## Workflow

```
course files --chunk--> data/course-chunks.jsonl --validate--> --ingest--> SQL Server --search / benchmark-->
```

Run everything from the solution root. Python 3.9+ is needed for the corpus tool
(`pip install python-docx pdfplumber` for Word/PDF input; Markdown and text need nothing).

### 1. Chunk your course material

```powershell
# Preview first. Nothing is written with --dry-run.
python tools/corpus/corpus_tool.py chunk notes/week06_linq.docx --course COMP212 --category Lecture --dry-run

# Write (first file creates the output; later files use --append)
python tools/corpus/corpus_tool.py chunk notes/week06_linq.docx --course COMP212 --out data/course-chunks.jsonl
python tools/corpus/corpus_tool.py chunk slides/Week12.pdf --course COMP212 --per-page --append --out data/course-chunks.jsonl
```

- Supported inputs: `.md`, `.txt`, `.docx`, `.pdf`. Export PowerPoint slides to PDF and use `--per-page`.
- The week is read from the file name (`week06_...`, `W12_...`); pass `--week N` if it cannot be detected.
- Each record's `source` is built as `file, section: heading` or `file, pages 3-4`. That is what the assistant cites,
  so use meaningful file names and headings.
- Defaults: chunks up to 1200 characters, split at headings, then paragraphs, then sentences. Code blocks stay whole.
  `--overlap 150` repeats the end of the previous chunk (sliding window).
- It refuses to overwrite a file or reuse a `recordId`. Use `--append`, `--overwrite` or `--id-prefix`.
- **Read the output.** Chunking is mechanical. Check that chunks are coherent and the text matches your source.
  Only ingest text from material your group is allowed to index and send to the embedding provider.

### 2. Validate

```powershell
python tools/corpus/corpus_tool.py validate data/course-chunks.jsonl --queries data/benchmark-queries.jsonl
```

Checks the same field limits as the C# ingester, duplicate IDs/content, the placeholder template, short/long chunks,
counts per course/category/week, progress toward 120 records (`--strict` makes it an error), and that every
`expected` ID in the benchmark queries exists in the corpus.

### 3. Ingest, search, benchmark

```powershell
# Env vars as in the main README: ACADEMICASSISTANT_MODE=Production and ACADEMICASSISTANT_SQL_CONNECTION_STRING
$ing = ".\tools\AcademicAssistant.Ingestion\AcademicAssistant.Ingestion.csproj"
dotnet run --project $ing -c Release -- --ingest .\data\course-chunks.jsonl
dotnet run --project $ing -c Release -- --search "How do I use async and await?" --course COMP212 --top 5
dotnet run --project $ing -c Release -- --benchmark .\data\benchmark-queries.jsonl --out .\benchmark-report.md
```

`--search` prints the ranking with similarity scores and marks results below the threshold, so you can see exactly
where the cut-off falls. `--benchmark` runs every labelled query through the real search service and writes a Markdown
report with Hit@1/3/5, Recall@5, MRR, a minimum-similarity threshold sweep, per-query results and a list of queries
to investigate. Put the report in the project write-up (it records model, corpus size and settings).

## The benchmark query file

`data/benchmark-queries.jsonl` has one question per line:

```json
{"id":"Q07","query":"When is the first test and which weeks does it cover?","courseCode":"COMP212","expected":["COMP212-OUTLINE-ASSESSMENT-001","COMP212-OUTLINE-WEEK07-001"]}
{"id":"N06","query":"How do I deploy a Docker container to Kubernetes?","courseCode":"COMP212","shouldAbstain":true}
```

- `expected` is the smallest set of record IDs that genuinely answers the question. Label from the source text, not from
  what the search returned, or the benchmark will only confirm itself.
- `shouldAbstain` questions have no expected records. Include near-topic ones the corpus does not cover (N06-N08);
  they are the hard cases for the threshold.
- The bundled 34 queries are written against the 16 course-outline records. **Add queries as the corpus grows**
  (aim for 40+ answerable, varied wording, several per week, plus questions you expect to fail).

## Tuning (re-run the benchmark after each change)

1. **Threshold.** Read the sweep table, pick the threshold that balances answering supported questions and
   abstaining on unsupported ones, then set `Search:MinimumNormalizedSimilarity` or
   `ACADEMICASSISTANT_MINIMUM_SIMILARITY`. The shipped 0.55 is a default, not a measured value.
2. **Chunk size / overlap.** Compare `--max-chars 800` vs `1200` and `--overlap 0` vs `150` (re-ingest each time).
3. **Embedding prefixes.** Nomic's docs recommend `search_document:` / `search_query:` prefixes for
   `nomic-embed-text`; the current code adds none. If you test it, change `ToEmbeddingText()` and the query embedding
   in `SqlServerVectorSearchService`, re-ingest everything, and compare reports.
   Changing the embedding model, its dimension or the text prepared for embedding means re-ingesting the whole corpus.

## Merging into your branch

New files (copy as-is): `tools/AcademicAssistant.Ingestion/SearchCommand.cs`, `RetrievalBenchmark.cs`,
`tools/corpus/*`, `data/benchmark-queries.jsonl`.

`tools/AcademicAssistant.Ingestion/Program.cs` needs three small edits. If your branch changed that file, apply them by hand:

1. Add `using AcademicAssistant.IngestionTool;` at the top.
2. In the `switch (args[0].ToLowerInvariant())`, before `default:` add:
   ```csharp
   case "--search":
       return await SearchCommand.RunAsync(args, options, embeddingService);
   case "--benchmark":
       return await RetrievalBenchmark.RunAsync(args, options, embeddingService);
   ```
3. (Optional) add the two usage lines to `PrintUsage()`.

No project file changes are needed. The new C# uses only APIs in the existing references and compiles for .NET 8 and later.

## Slide decks (.pptx or PDFs exported from slides)

`chunk` reads `.pptx` directly; add `--slides` for a PDF deck. Bullet glyphs and page numbers are cleaned, lines repeated on many slides (footers) are dropped, neighbouring slides are packed up to `--max-chars`, and slides with no text besides the title (pictures, code screenshots) are skipped and listed in the output. Useful flags: `--strip REGEX` (repeatable) to drop a name or copyright line, `--source-name` to cite the original file name, `--week N` to override the week read from the title slide.

`validate` now accepts several corpus files at once and checks duplicate IDs across them: `validate data/COMP212-*-chunks.jsonl --queries data/benchmark-queries.jsonl --strict`.
