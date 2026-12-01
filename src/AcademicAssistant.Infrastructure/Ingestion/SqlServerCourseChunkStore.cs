using System.Data;
using System.Text.Json;
using AcademicAssistant.Infrastructure.Configuration;
using Microsoft.Data.SqlClient;

namespace AcademicAssistant.Infrastructure.Ingestion;

public sealed class SqlServerCourseChunkStore(AssistantIntegrationOptions options)
{
    public async Task UpsertAsync(
        CourseChunkDocument document,
        float[] embedding,
        string embeddingModel,
        CancellationToken cancellationToken = default)
    {
        document.Validate();
        if (embedding.Length != options.Embeddings.Dimensions)
            throw new InvalidOperationException($"Record {document.RecordId}: embedding dimension {embedding.Length} does not match VECTOR({options.Embeddings.Dimensions}).");
        if (embedding.Any(value => !float.IsFinite(value)))
            throw new InvalidOperationException($"Record {document.RecordId}: embedding contains a non-finite value.");

        var dimensions = options.Embeddings.Dimensions;
        var sql = $"""
            DECLARE @Vector VECTOR({dimensions}) = CAST(@EmbeddingJson AS VECTOR({dimensions}));

            UPDATE dbo.CourseChunks
            SET CourseCode = @CourseCode,
                SourceTitle = @SourceTitle,
                Category = @Category,
                WeekNumber = @WeekNumber,
                Source = @Source,
                Content = @Content,
                Embedding = @Vector,
                EmbeddingModel = @EmbeddingModel,
                UpdatedAtUtc = SYSUTCDATETIME()
            WHERE RecordId = @RecordId;

            IF @@ROWCOUNT = 0
            BEGIN
                INSERT INTO dbo.CourseChunks
                    (RecordId, CourseCode, SourceTitle, Category, WeekNumber, Source, Content, Embedding, EmbeddingModel)
                VALUES
                    (@RecordId, @CourseCode, @SourceTitle, @Category, @WeekNumber, @Source, @Content, @Vector, @EmbeddingModel);
            END;
            """;

        await using var connection = new SqlConnection(options.SqlServer.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection)
        {
            CommandTimeout = options.SqlServer.CommandTimeoutSeconds
        };
        command.Parameters.Add("@EmbeddingJson", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(embedding);
        command.Parameters.Add("@RecordId", SqlDbType.NVarChar, 128).Value = document.RecordId;
        command.Parameters.Add("@CourseCode", SqlDbType.NVarChar, 32).Value = document.CourseCode;
        command.Parameters.Add("@SourceTitle", SqlDbType.NVarChar, 256).Value = document.SourceTitle;
        command.Parameters.Add("@Category", SqlDbType.NVarChar, 64).Value = document.Category;
        command.Parameters.Add("@WeekNumber", SqlDbType.Int).Value = document.WeekNumber;
        command.Parameters.Add("@Source", SqlDbType.NVarChar, 1024).Value = document.Source;
        command.Parameters.Add("@Content", SqlDbType.NVarChar, -1).Value = document.Content;
        command.Parameters.Add("@EmbeddingModel", SqlDbType.NVarChar, 128).Value = embeddingModel;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
