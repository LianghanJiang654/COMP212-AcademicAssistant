using System.Globalization;
using System.Text;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;
using AcademicAssistant.Infrastructure.Search;

namespace AcademicAssistant.IngestionTool;

internal static class CliArgs
{
    /// <summary>Returns the value following <paramref name="name"/> (e.g. "--top 5"), or null.</summary>
    public static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }

        return null;
    }
}

/// <summary>
/// --search "question" [--course COMP212] [--top 5]
/// Runs one real vector search (query embedding + VECTOR_DISTANCE) and prints the ranking with scores.
/// The minimum-similarity threshold is NOT applied here so you can see where the cut-off falls.
/// </summary>
internal static class SearchCommand
{
    public static async Task<int> RunAsync(string[] args, AssistantIntegrationOptions options, IEmbeddingService embeddingService)
    {
        if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException("Usage: --search \"your question\" [--course COMP212] [--top 5]");

        var query = args[1];
        var course = CliArgs.ReadOption(args, "--course") ?? string.Empty;
        var top = int.TryParse(CliArgs.ReadOption(args, "--top"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTop)
            ? parsedTop
            : 5;

        var threshold = options.Search.MinimumNormalizedSimilarity;
        options.Search.MinimumNormalizedSimilarity = 0; // show the full ranking; the threshold is only reported
        ICourseSearchService service = new SqlServerVectorSearchService(options, embeddingService);
        var results = await service.SearchAsync(query, course, top);

        Console.WriteLine(Format(query, course, top, embeddingService.ModelName, threshold, results));
        return 0;
    }

    internal static string Format(
        string query,
        string course,
        int top,
        string modelName,
        double threshold,
        IReadOnlyList<CourseChunk> results)
    {
        var text = new StringBuilder();
        text.AppendLine($"Query: {query}");
        text.AppendLine($"Embedding model: {modelName} | course filter: {(string.IsNullOrWhiteSpace(course) ? "(none)" : course)} | top {top} | threshold {threshold.ToString("0.00", CultureInfo.InvariantCulture)}");
        text.AppendLine();

        if (results.Count == 0)
        {
            text.AppendLine("No rows were returned. Check that the corpus was ingested with this embedding model (--check-corpus).");
            return text.ToString();
        }

        for (var i = 0; i < results.Count; i++)
        {
            var chunk = results[i];
            var status = chunk.Similarity >= threshold ? "[ok]   " : "[below]";
            text.AppendLine($"{i + 1,2}. {chunk.Similarity.ToString("0.0000", CultureInfo.InvariantCulture)} {status} {chunk.RecordId} (week {chunk.WeekNumber}, {chunk.Category})");
            text.AppendLine($"      source: {chunk.Source}");
            text.AppendLine($"      {Snippet(chunk.Content, 160)}");
        }

        text.AppendLine();
        text.AppendLine(results[0].Similarity >= threshold
            ? "Top result meets the threshold: the assistant would answer from this evidence."
            : "Top result is below the threshold: the assistant would abstain (insufficient evidence).");
        return text.ToString();
    }

    private static string Snippet(string content, int length)
    {
        var flat = string.Join(' ', content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= length ? flat : flat[..length].TrimEnd() + "...";
    }
}
