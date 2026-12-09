# Retrieval benchmark report

- Run (UTC): 2026-12-09 07:54
- Embedding model: `ollama:nomic-embed-text:dims768`
- Corpus size for this model: 16 records
- Query file: `benchmark-queries.jsonl` (26 answerable, 8 should-abstain)
- Retrieval depth: top 10; configured minimum similarity: 0.55

## Ranking quality (threshold-independent)

| Metric | Value |
|---|---|
| Hit@1 | 69.2% |
| Hit@3 | 88.5% |
| Hit@5 | 96.2% |
| Recall@5 | 88.5% |
| MRR | 0.808 |

Hit@k = share of answerable questions with at least one expected record in the top k. Recall@5 = share of each question's expected records found in the top 5, averaged. MRR = mean of 1/rank of the first expected record. Precision@k is not reported because most questions have only one or two expected records, which caps it well below 1.

## Minimum-similarity threshold sweep

| Threshold | Supported questions answered | Unsupported questions abstained | Balanced |
|---|---|---|---|
| 0.30 | 96.2% | 0.0% | 48.1% |
| 0.35 | 96.2% | 0.0% | 48.1% |
| 0.40 | 96.2% | 25.0% | 60.6% |
| 0.45 | 96.2% | 75.0% | 85.6% |
| 0.50 (best) | 92.3% | 100.0% | 96.2% |
| 0.55 (configured) | 73.1% | 100.0% | 86.5% |
| 0.60 | 46.2% | 100.0% | 73.1% |
| 0.65 | 34.6% | 100.0% | 67.3% |
| 0.70 | 15.4% | 100.0% | 57.7% |
| 0.75 | 7.7% | 100.0% | 53.8% |
| 0.80 | 0.0% | 100.0% | 50.0% |
| 0.85 | 0.0% | 100.0% | 50.0% |

Supported = at least one expected record in the top 5 with similarity at or above the threshold. Abstained = the top result is below the threshold. Balanced is the mean of the two. Ties are resolved to the middle of the tied range. Choose the threshold from this table, set `Search:MinimumNormalizedSimilarity` or `ACADEMICASSISTANT_MINIMUM_SIMILARITY`, and re-run.

## Per-query results

| Id | Type | Query | First relevant rank | Top 1 | Top 1 similarity |
|---|---|---|---|---|---|
| Q01 | answerable | What is the course about and which technologies does it cover? | 6 | COMP212-OUTLINE-WEEK04-001 | 0.642 |
| Q02 | answerable | Which course do I need to have completed before taking COMP212? | 1 | COMP212-OUTLINE-OVERVIEW-001 | 0.677 |
| Q03 | answerable | How many hours is the course? | 1 | COMP212-OUTLINE-OVERVIEW-001 | 0.574 |
| Q04 | answerable | What are the learning outcomes I should be able to demonstrate? | 1 | COMP212-OUTLINE-OVERVIEW-001 | 0.571 |
| Q05 | answerable | How is my final mark split between the labs, the test and the group project? | 2 | COMP212-OUTLINE-WEEK14-001 | 0.556 |
| Q06 | answerable | How much is the group project worth? | 2 | COMP212-OUTLINE-WEEK14-001 | 0.558 |
| Q07 | answerable | When is the first test and which weeks does it cover? | 2 | COMP212-OUTLINE-WEEK06-001 | 0.564 |
| Q08 | answerable | What does Lab 5 cover and when is it scheduled? | 4 | COMP212-OUTLINE-WEEK05-001 | 0.608 |
| Q09 | answerable | What is Lab 2 about and which week is it due around? | 3 | COMP212-OUTLINE-WEEK01-001 | 0.667 |
| Q10 | answerable | What is Lab 4 about? | 2 | COMP212-OUTLINE-WEEK04-001 | 0.587 |
| Q11 | answerable | Which week introduces arrays, linked lists and doubly linked lists? | 1 | COMP212-OUTLINE-WEEK01-001 | 0.763 |
| Q12 | answerable | When do we learn about stacks and queues? | 1 | COMP212-OUTLINE-WEEK02-001 | 0.615 |
| Q13 | answerable | Which week covers dictionaries, sets and hash tables? | 1 | COMP212-OUTLINE-WEEK03-001 | 0.777 |
| Q14 | answerable | How do I keep an app responsive using async and await? | 1 | COMP212-OUTLINE-WEEK04-001 | 0.510 |
| Q15 | answerable | What is the difference between asynchronous and parallel programming? | 1 | COMP212-OUTLINE-WEEK04-001 | 0.627 |
| Q16 | answerable | Where do we learn XAML styles and basic data binding? | 1 | COMP212-OUTLINE-WEEK05-001 | 0.643 |
| Q17 | answerable | What are Fallback, StringFormat and Converter in data binding? | 1 | COMP212-OUTLINE-WEEK06-001 | 0.578 |
| Q18 | answerable | When do we build reusable UserControls and apply MVVM to larger apps? | 4 | COMP212-OUTLINE-WEEK13-001 | 0.584 |
| Q19 | answerable | How do I generate model classes from an existing database with EF Core? | 1 | COMP212-OUTLINE-WEEK08-001 | 0.539 |
| Q20 | answerable | Which week teaches the Command pattern together with MVVM and CRUD? | 1 | COMP212-OUTLINE-WEEK09-001 | 0.735 |
| Q21 | answerable | When do we use ML.NET and run pretrained ONNX models? | 1 | COMP212-OUTLINE-WEEK10-001 | 0.662 |
| Q22 | answerable | When do we generate embeddings with Ollama and do semantic search in SQL Server? | 1 | COMP212-OUTLINE-WEEK11-001 | 0.710 |
| Q23 | answerable | How do I design a RAG pipeline with text chunking and sliding-window overlap? | 1 | COMP212-OUTLINE-WEEK12-001 | 0.585 |
| Q24 | answerable | What does Microsoft.Extensions.AI middleware provide? | 1 | COMP212-OUTLINE-WEEK12-001 | 0.576 |
| Q25 | answerable | How do I build a WPF chatbot that streams model tokens and supports cancellation? | 1 | COMP212-OUTLINE-WEEK13-001 | 0.664 |
| Q26 | answerable | When is the group project presentation? | 1 | COMP212-OUTLINE-WEEK14-001 | 0.694 |
| N01 | should abstain | How does photosynthesis convert sunlight into chemical energy? | - | COMP212-OUTLINE-WEEK04-001 | 0.385 |
| N02 | should abstain | What is the capital city of Australia? | - | COMP212-OUTLINE-WEEK10-001 | 0.380 |
| N03 | should abstain | Give me a recipe for chocolate chip cookies. | - | COMP212-OUTLINE-WEEK12-001 | 0.452 |
| N04 | should abstain | What are the common symptoms of the flu? | - | COMP212-OUTLINE-WEEK05-001 | 0.426 |
| N05 | should abstain | Who won the most recent NBA championship? | - | COMP212-OUTLINE-WEEK07-001 | 0.407 |
| N06 | should abstain | How do I deploy a Docker container to a Kubernetes cluster? | - | COMP212-OUTLINE-WEEK09-001 | 0.420 |
| N07 | should abstain | How do I write a list comprehension in Python? | - | COMP212-OUTLINE-WEEK01-001 | 0.461 |
| N08 | should abstain | How do I set up a React component with hooks? | - | COMP212-OUTLINE-WEEK12-001 | 0.406 |

## Queries to investigate

- Q01: expected COMP212-OUTLINE-OVERVIEW-001; first relevant rank 6; top 1 was COMP212-OUTLINE-WEEK04-001. Check the chunk wording, the expected label, or the query.
- Q08: expected COMP212-OUTLINE-ASSESSMENT-001, COMP212-OUTLINE-WEEK10-001; first relevant rank 4; top 1 was COMP212-OUTLINE-WEEK05-001. Check the chunk wording, the expected label, or the query.
- Q18: expected COMP212-OUTLINE-WEEK07-001; first relevant rank 4; top 1 was COMP212-OUTLINE-WEEK13-001. Check the chunk wording, the expected label, or the query.
