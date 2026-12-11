using System.Globalization;
using System.Text;
using System.Text.Json;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;
using AcademicAssistant.Infrastructure.Search;
using Microsoft.Data.SqlClient;

namespace AcademicAssistant.IngestionTool;

/// <summary>One benchmark question. Expected is the minimal set of record IDs that answer it.</summary>
internal sealed record BenchmarkQuery(
    string Id,
    string Query,
    string? CourseCode,
    string[]? Expected,
    bool ShouldAbstain);

internal sealed record QueryOutcome(BenchmarkQuery Query, IReadOnlyList<CourseChunk> Ranked, int FirstHitRank)
{
    public bool IsAnswerable => !Query.ShouldAbstain;
    public IReadOnlyList<string> ExpectedIds => Query.Expected ?? Array.Empty<string>();
    public double TopSimilarity => Ranked.Count > 0 ? Ranked[0].Similarity : 0;
    public string TopRecordId => Ranked.Count > 0 ? Ranked[0].RecordId : "-";
}

internal sealed record ThresholdRow(double Threshold, double? Coverage, double? Abstention, double Balanced);

internal sealed record BenchmarkSummary(
    int Answerable,
    int Unanswerable,
    double? HitAt1,
    double? HitAt3,
    double? HitAt5,
    double? RecallAt5,
    double? Mrr,
    IReadOnlyList<ThresholdRow> Sweep,
    ThresholdRow Configured,
    ThresholdRow Best);

/// <summary>
/// --benchmark &lt;queries.jsonl&gt; [--out benchmark-report.md]
/// Measures retrieval quality of the real SQL Server vector search against labelled questions.
/// Rank metrics (Hit@k, Recall@5, MRR) are threshold-independent; the threshold sweep shows how the
/// minimum-similarity cut-off trades answering supported questions against abstaining on unsupported ones.
/// </summary>
internal static class RetrievalBenchmark
{
    private const int RetrievalDepth = 10;

    public static async Task<int> RunAsync(string[] args, AssistantIntegrationOptions options, IEmbeddingService embeddingService)
    {
        if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException("Usage: --benchmark <queries.jsonl> [--out benchmark-report.md]");

        var queriesPath = Path.GetFullPath(args[1]);
        if (!File.Exists(queriesPath))
            throw new FileNotFoundException("Benchmark query file was not found.", queriesPath);
        var outputPath = Path.GetFullPath(CliArgs.ReadOption(args, "--out") ?? "benchmark-report.md");

        var queries = LoadQueries(queriesPath);
        var configuredThreshold = options.Search.MinimumNormalizedSimilarity;
        options.Search.MinimumNormalizedSimilarity = 0; // retrieve the full ranking; thresholds are applied in memory
        var depth = Math.Min(RetrievalDepth, options.Search.MaximumTopK);
        ICourseSearchService service = new SqlServerVectorSearchService(options, embeddingService);

        Console.WriteLine($"Running {queries.Count} benchmark queries against {embeddingService.ModelName} (retrieval depth {depth})...");
        var outcomes = await RunQueriesAsync(service, queries, depth);
        var summary = Summarize(outcomes, configuredThreshold);
        var corpusCount = await CountCorpusAsync(options, embeddingService.ModelName);

        var report = BuildReport(
            outcomes,
            summary,
            Path.GetFileName(queriesPath),
            embeddingService.ModelName,
            corpusCount,
            depth,
            configuredThreshold);
        await File.WriteAllTextAsync(outputPath, report, new UTF8Encoding(false));

        Console.WriteLine();
        Console.WriteLine(BuildConsoleSummary(summary, configuredThreshold));
        Console.WriteLine($"Full report written to {outputPath}");
        return 0;
    }

    internal static IReadOnlyList<BenchmarkQuery> LoadQueries(string path)
    {
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var queries = new List<BenchmarkQuery>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lineNumber = 0;

        foreach (var line in File.ReadLines(path))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;

            var query = JsonSerializer.Deserialize<BenchmarkQuery>(line, json)
                ?? throw new InvalidDataException($"Line {lineNumber}: empty query record.");
            if (string.IsNullOrWhiteSpace(query.Id))
                throw new InvalidDataException($"Line {lineNumber}: 'id' is required.");
            if (!ids.Add(query.Id))
                throw new InvalidDataException($"Line {lineNumber}: duplicate id '{query.Id}'.");
            if (string.IsNullOrWhiteSpace(query.Query) || query.Query.Length > 4000)
                throw new InvalidDataException($"Line {lineNumber} ({query.Id}): 'query' is required and must be at most 4000 characters.");

            var expected = query.Expected ?? Array.Empty<string>();
            if (!query.ShouldAbstain && expected.Length == 0)
                throw new InvalidDataException($"Line {lineNumber} ({query.Id}): an answerable query needs at least one expected record ID (or set shouldAbstain=true).");
            if (query.ShouldAbstain && expected.Length > 0)
                throw new InvalidDataException($"Line {lineNumber} ({query.Id}): a shouldAbstain query must not list expected record IDs.");

            queries.Add(query with { Expected = expected });
        }

        if (queries.Count == 0)
            throw new InvalidDataException("The benchmark query file contained no queries.");
        return queries;
    }

    internal static async Task<List<QueryOutcome>> RunQueriesAsync(
        ICourseSearchService service,
        IReadOnlyList<BenchmarkQuery> queries,
        int depth)
    {
        var outcomes = new List<QueryOutcome>(queries.Count);
        foreach (var query in queries)
        {
            var ranked = await service.SearchAsync(query.Query, query.CourseCode ?? string.Empty, depth);
            var expected = new HashSet<string>(query.Expected ?? Array.Empty<string>(), StringComparer.Ordinal);

            var firstHitRank = 0;
            for (var i = 0; i < ranked.Count; i++)
            {
                if (expected.Contains(ranked[i].RecordId))
                {
                    firstHitRank = i + 1;
                    break;
                }
            }

            outcomes.Add(new QueryOutcome(query, ranked, firstHitRank));
            var rankText = firstHitRank == 0 ? "none" : firstHitRank.ToString(CultureInfo.InvariantCulture);
            var top = ranked.Count > 0
                ? $"{ranked[0].RecordId} ({ranked[0].Similarity.ToString("0.000", CultureInfo.InvariantCulture)})"
                : "no rows";
            var kind = query.ShouldAbstain ? "negative  " : "answerable";
            Console.WriteLine($"  {query.Id,-12} {kind} first relevant rank: {rankText,-4} top1: {top}");
        }

        return outcomes;
    }

    internal static BenchmarkSummary Summarize(IReadOnlyList<QueryOutcome> outcomes, double configuredThreshold)
    {
        var answerable = outcomes.Where(o => o.IsAnswerable).ToList();
        var negatives = outcomes.Where(o => !o.IsAnswerable).ToList();

        double? HitAt(int k) => answerable.Count == 0
            ? null
            : answerable.Count(o => o.FirstHitRank > 0 && o.FirstHitRank <= k) / (double)answerable.Count;

        double? recallAt5 = answerable.Count == 0
            ? null
            : answerable.Average(o =>
            {
                var top5 = new HashSet<string>(o.Ranked.Take(5).Select(c => c.RecordId), StringComparer.Ordinal);
                return o.ExpectedIds.Count(top5.Contains) / (double)o.ExpectedIds.Count;
            });

        double? mrr = answerable.Count == 0
            ? null
            : answerable.Average(o => o.FirstHitRank > 0 ? 1.0 / o.FirstHitRank : 0.0);

        ThresholdRow RowFor(double threshold)
        {
            double? coverage = answerable.Count == 0
                ? null
                : answerable.Count(o => o.Ranked.Take(5).Any(c =>
                      o.ExpectedIds.Contains(c.RecordId) && c.Similarity >= threshold)) / (double)answerable.Count;
            double? abstention = negatives.Count == 0
                ? null
                : negatives.Count(o => o.Ranked.Count == 0 || o.Ranked[0].Similarity < threshold) / (double)negatives.Count;

            var parts = new[] { coverage, abstention }.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            return new ThresholdRow(threshold, coverage, abstention, parts.Length == 0 ? 0 : parts.Average());
        }

        var thresholds = new SortedSet<double>();
        for (var step = 30; step <= 85; step += 5)
            thresholds.Add(step / 100.0);
        thresholds.Add(Math.Round(configuredThreshold, 2));

        var sweep = thresholds.Select(RowFor).ToList();
        var maxBalanced = sweep.Max(r => r.Balanced);
        var tied = sweep.Where(r => Math.Abs(r.Balanced - maxBalanced) < 1e-9).ToList();
        var best = tied[tied.Count / 2];

        return new BenchmarkSummary(
            answerable.Count,
            negatives.Count,
            HitAt(1),
            HitAt(3),
            HitAt(5),
            recallAt5,
            mrr,
            sweep,
            RowFor(Math.Round(configuredThreshold, 2)),
            best);
    }

    internal static string BuildConsoleSummary(BenchmarkSummary summary, double configuredThreshold)
    {
        var text = new StringBuilder();
        text.AppendLine($"Queries: {summary.Answerable} answerable, {summary.Unanswerable} should-abstain");
        text.AppendLine($"Hit@1 {Percent(summary.HitAt1)} | Hit@3 {Percent(summary.HitAt3)} | Hit@5 {Percent(summary.HitAt5)} | Recall@5 {Percent(summary.RecallAt5)} | MRR {Decimal(summary.Mrr)}");
        text.AppendLine($"At the configured threshold {Decimal(configuredThreshold, 2)}: answers supported questions {Percent(summary.Configured.Coverage)}, abstains on unsupported {Percent(summary.Configured.Abstention)}");
        text.Append($"Best balanced threshold in the sweep: {Decimal(summary.Best.Threshold, 2)} (supported {Percent(summary.Best.Coverage)}, abstain {Percent(summary.Best.Abstention)})");
        return text.ToString();
    }

    internal static string BuildReport(
        IReadOnlyList<QueryOutcome> outcomes,
        BenchmarkSummary summary,
        string queryFileName,
        string modelName,
        long? corpusCount,
        int depth,
        double configuredThreshold)
    {
        var text = new StringBuilder();
        text.AppendLine("# Retrieval benchmark report");
        text.AppendLine();
        text.AppendLine($"- Run (UTC): {DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
        text.AppendLine($"- Embedding model: `{modelName}`");
        text.AppendLine($"- Corpus size for this model: {(corpusCount.HasValue ? corpusCount.Value.ToString(CultureInfo.InvariantCulture) : "unknown")} records");
        text.AppendLine($"- Query file: `{queryFileName}` ({summary.Answerable} answerable, {summary.Unanswerable} should-abstain)");
        text.AppendLine($"- Retrieval depth: top {depth}; configured minimum similarity: {Decimal(configuredThreshold, 2)}");
        text.AppendLine();

        text.AppendLine("## Ranking quality (threshold-independent)");
        text.AppendLine();
        text.AppendLine("| Metric | Value |");
        text.AppendLine("|---|---|");
        text.AppendLine($"| Hit@1 | {Percent(summary.HitAt1)} |");
        text.AppendLine($"| Hit@3 | {Percent(summary.HitAt3)} |");
        text.AppendLine($"| Hit@5 | {Percent(summary.HitAt5)} |");
        text.AppendLine($"| Recall@5 | {Percent(summary.RecallAt5)} |");
        text.AppendLine($"| MRR | {Decimal(summary.Mrr)} |");
        text.AppendLine();
        text.AppendLine("Hit@k = share of answerable questions with at least one expected record in the top k. Recall@5 = share of each question's expected records found in the top 5, averaged. MRR = mean of 1/rank of the first expected record. Precision@k is not reported because most questions have only one or two expected records, which caps it well below 1.");
        text.AppendLine();

        text.AppendLine("## Minimum-similarity threshold sweep");
        text.AppendLine();
        text.AppendLine("| Threshold | Supported questions answered | Unsupported questions abstained | Balanced |");
        text.AppendLine("|---|---|---|---|");
        foreach (var row in summary.Sweep)
        {
            var marker = Math.Abs(row.Threshold - configuredThreshold) < 0.0051 ? " (configured)" : string.Empty;
            var best = Math.Abs(row.Threshold - summary.Best.Threshold) < 1e-9 ? " (best)" : string.Empty;
            text.AppendLine($"| {Decimal(row.Threshold, 2)}{marker}{best} | {Percent(row.Coverage)} | {Percent(row.Abstention)} | {Percent(row.Balanced)} |");
        }

        text.AppendLine();
        text.AppendLine("Supported = at least one expected record in the top 5 with similarity at or above the threshold. Abstained = the top result is below the threshold. Balanced is the mean of the two. Ties are resolved to the middle of the tied range. Choose the threshold from this table, set `Search:MinimumNormalizedSimilarity` or `ACADEMICASSISTANT_MINIMUM_SIMILARITY`, and re-run.");
        text.AppendLine();

        text.AppendLine("## Per-query results");
        text.AppendLine();
        text.AppendLine("| Id | Type | Query | First relevant rank | Top 1 | Top 1 similarity |");
        text.AppendLine("|---|---|---|---|---|---|");
        foreach (var outcome in outcomes)
        {
            var type = outcome.IsAnswerable ? "answerable" : "should abstain";
            var rank = !outcome.IsAnswerable ? "-" : outcome.FirstHitRank == 0 ? "not in top " + depth.ToString(CultureInfo.InvariantCulture) : outcome.FirstHitRank.ToString(CultureInfo.InvariantCulture);
            var query = outcome.Query.Query.Replace("|", "\\|", StringComparison.Ordinal);
            text.AppendLine($"| {outcome.Query.Id} | {type} | {query} | {rank} | {outcome.TopRecordId} | {Decimal(outcome.TopSimilarity)} |");
        }

        var misses = outcomes.Where(o => o.IsAnswerable && (o.FirstHitRank == 0 || o.FirstHitRank > 3)).ToList();
        text.AppendLine();
        text.AppendLine("## Queries to investigate");
        text.AppendLine();
        if (misses.Count == 0)
        {
            text.AppendLine("Every answerable question had an expected record in the top 3.");
        }
        else
        {
            foreach (var miss in misses)
            {
                var expected = string.Join(", ", miss.ExpectedIds);
                text.AppendLine($"- {miss.Query.Id}: expected {expected}; first relevant rank {(miss.FirstHitRank == 0 ? "none" : miss.FirstHitRank.ToString(CultureInfo.InvariantCulture))}; top 1 was {miss.TopRecordId}. Check the chunk wording, the expected label, or the query.");
            }
        }

        var leaks = outcomes.Where(o => !o.IsAnswerable && o.TopSimilarity >= configuredThreshold).ToList();
        if (leaks.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Should-abstain queries that would still be answered at the configured threshold: " +
                            string.Join(", ", leaks.Select(l => $"{l.Query.Id} ({Decimal(l.TopSimilarity)})")) + ".");
        }

        return text.ToString();
    }

    private static async Task<long?> CountCorpusAsync(AssistantIntegrationOptions options, string modelName)
    {
        try
        {
            await using var connection = new SqlConnection(options.SqlServer.ConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(
                "SELECT COUNT_BIG(*) FROM dbo.CourseChunks WHERE EmbeddingModel = @Model;",
                connection);
            command.Parameters.Add("@Model", System.Data.SqlDbType.NVarChar, 128).Value = modelName;
            var value = await command.ExecuteScalarAsync();
            return value is null or DBNull ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return null; // the count is report metadata only
        }
    }

    private static string Percent(double? value)
        => value.HasValue ? (value.Value * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "n/a";

    private static string Decimal(double? value, int digits = 3)
        => value.HasValue ? value.Value.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : "n/a";
}
