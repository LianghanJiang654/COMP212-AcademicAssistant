using System.Data;
using System.Text.Json;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;
using Microsoft.Data.SqlClient;

namespace AcademicAssistant.Infrastructure.Search;

/// <summary>
/// Production semantic search adapter. It embeds the query with the configured model,
/// then uses SQL Server 2025 VECTOR_DISTANCE('cosine', ...) against dbo.CourseChunks.
/// Similarity is reported on a positive 0..1 scale as max(0, 1 - cosineDistance), preserving rank order.
/// </summary>
public sealed class SqlServerVectorSearchService : ICourseSearchService
{
    private readonly AssistantIntegrationOptions _options;
    private readonly IEmbeddingService _embeddingService;

    public SqlServerVectorSearchService(AssistantIntegrationOptions options, IEmbeddingService embeddingService)
    {
        _options = options;
        _embeddingService = embeddingService;
    }

    public async Task<IReadOnlyList<CourseChunk>> SearchAsync(
        string query,
        string courseCode,
        int topK,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new ArgumentException("Enter a search question.", nameof(query));
        if (query.Length > 4000)
            throw new ArgumentException("Search query cannot exceed 4000 characters.", nameof(query));
        if (topK is < 1 || topK > _options.Search.MaximumTopK)
            throw new ArgumentOutOfRangeException(nameof(topK), $"Top-K must be between 1 and {_options.Search.MaximumTopK}.");

        var embedding = await _embeddingService.EmbedAsync(query, cancellationToken);
        if (embedding.Length != _options.Embeddings.Dimensions)
            throw new InvalidOperationException("The query embedding dimension does not match the configured SQL vector dimension.");

        var embeddingJson = JsonSerializer.Serialize(embedding);
        // The dimension is an application-validated integer (1..1998), not user SQL input.
        var dimensions = _options.Embeddings.Dimensions;
        var sql = $"""
            DECLARE @QueryEmbedding VECTOR({dimensions}) = CAST(@EmbeddingJson AS VECTOR({dimensions}));

            SELECT TOP (@TopK)
                RecordId,
                CourseCode,
                SourceTitle,
                Category,
                WeekNumber,
                Content,
                Source,
                VECTOR_DISTANCE('cosine', Embedding, @QueryEmbedding) AS CosineDistance
            FROM dbo.CourseChunks
            WHERE (@CourseCode IS NULL OR CourseCode = @CourseCode)
              AND EmbeddingModel = @EmbeddingModel
            ORDER BY CosineDistance ASC, RecordId ASC;
            """;

        var results = new List<CourseChunk>(topK);
        await using var connection = new SqlConnection(_options.SqlServer.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection)
        {
            CommandTimeout = _options.SqlServer.CommandTimeoutSeconds
        };
        command.Parameters.Add("@EmbeddingJson", SqlDbType.NVarChar, -1).Value = embeddingJson;
        command.Parameters.Add("@TopK", SqlDbType.Int).Value = topK;
        var normalizedCourseCode = string.IsNullOrWhiteSpace(courseCode) ? null : courseCode.Trim();
        command.Parameters.Add("@CourseCode", SqlDbType.NVarChar, 32).Value = (object?)normalizedCourseCode ?? DBNull.Value;
        command.Parameters.Add("@EmbeddingModel", SqlDbType.NVarChar, 128).Value = _embeddingService.ModelName;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            // Read columns strictly in SELECT order (ordinals 0..7). This keeps the reader valid even when
            // sequential access is in effect, where reading a lower ordinal after a higher one throws.
            var recordId = reader.GetString(0);
            var chunkCourseCode = reader.GetString(1);
            var sourceTitle = reader.GetString(2);
            var category = reader.GetString(3);
            var weekNumber = reader.GetInt32(4);
            var content = reader.GetString(5);
            var source = reader.GetString(6);
            var distance = Convert.ToDouble(reader.GetValue(7), System.Globalization.CultureInfo.InvariantCulture);

            var normalizedSimilarity = Math.Clamp(1.0 - distance, 0.0, 1.0);
            if (normalizedSimilarity < _options.Search.MinimumNormalizedSimilarity)
                continue;

            results.Add(new CourseChunk(
                chunkCourseCode,
                sourceTitle,
                category,
                weekNumber,
                content,
                Math.Round(normalizedSimilarity, 4),
                recordId,
                source));
        }

        return results;
    }
}
