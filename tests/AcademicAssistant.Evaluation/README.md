# Retrieval Evaluation

The WPF Evaluation page executes eight checks when **Run evaluation** is clicked. It runs against whichever adapters are selected in `appsettings.json` / environment variables.

1. **Retrieval relevance** — requires positive COMP212 results for a LINQ query, relevant LINQ/Where/Select/OrderBy content, complete source metadata and a valid 0–1 relevance score.
2. **Course filtering** — compares unfiltered and COMP212-filtered searches, requires a positive relevant result, verifies all filtered rows belong to COMP212 and verifies that filtered record IDs exist in the unfiltered result set.
3. **Top-K count and ranking** — requests three records, accepts 1–3 results (the threshold or corpus can reduce count), verifies descending relevance and unique record IDs.
4. **Insufficient-evidence abstention** — a photosynthesis query must return no COMP212 course evidence and the assistant must abstain without citations.
5. **Source citations** — every citation ID and every metadata field (course, title, week and source) must match an exact retrieved chunk; duplicate citations fail.
6. **RAG / non-RAG isolation** — RAG must use retrieved evidence and traceable citations; non-RAG is called with no evidence, returns no citations and does not echo course record IDs.
7. **Search query refresh** — LINQ and OOP queries must return separate topic-relevant record sets, while an unsupported query returns no result.
8. **Agent multi-turn follow-up** — a context-only follow-up must be answered with a student `.Where(...)` example and citations from that turn's evidence.

## Scope and limitations

- In `Demo` mode, the checks validate the deterministic sample adapters. They do not establish semantic-vector quality or LLM quality.
- In `Production` mode, the checks call the configured SQL Server and live chat provider. They require a source-reviewed corpus containing the topics used by the checks. A missing corpus record should be treated as a dataset/setup issue, not hidden as a passing check.
- The eight checks are a repeatable smoke/evaluation set, not a statistically valid retrieval benchmark. For reporting, record corpus version, embedding model, threshold, Top-K, query list, expected IDs and actual IDs.
