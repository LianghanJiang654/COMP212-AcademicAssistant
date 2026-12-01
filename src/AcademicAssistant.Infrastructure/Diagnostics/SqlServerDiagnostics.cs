using AcademicAssistant.Infrastructure.Configuration;
using Microsoft.Data.SqlClient;

namespace AcademicAssistant.Infrastructure.Diagnostics;

/// <summary>Checks the SQL Server version, native VECTOR_DISTANCE support, schema and corpus.</summary>
public sealed class SqlServerDiagnostics(AssistantIntegrationOptions options)
{
    public async Task<string> CheckAsync(bool requireCompatibleCorpus = false, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(options.SqlServer.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using (var versionCommand = new SqlCommand(
            "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), CAST(SERVERPROPERTY('ProductMajorVersion') AS int);",
            connection)
        {
            CommandTimeout = options.SqlServer.CommandTimeoutSeconds
        })
        await using (var reader = await versionCommand.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("SQL Server did not return its version information.");

            var version = reader.GetString(0);
            var majorVersion = reader.GetInt32(1);
            if (majorVersion < 17)
                throw new InvalidOperationException($"Connected SQL Server version {version} is not SQL Server 2025 (17.x) or newer. Native VECTOR and VECTOR_DISTANCE are required.");
        }

        // Exercise the native vector type/function rather than relying only on the version string.
        await using (var vectorCommand = new SqlCommand("""
            DECLARE @Left VECTOR(2) = CAST('[1.0, 0.0]' AS VECTOR(2));
            DECLARE @Right VECTOR(2) = CAST('[1.0, 0.0]' AS VECTOR(2));
            SELECT CAST(VECTOR_DISTANCE('cosine', @Left, @Right) AS float);
            """, connection)
        {
            CommandTimeout = options.SqlServer.CommandTimeoutSeconds
        })
        {
            var distance = Convert.ToDouble(await vectorCommand.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture);
            if (!double.IsFinite(distance) || distance < -0.0001 || distance > 2.0001)
                throw new InvalidOperationException($"SQL Server VECTOR_DISTANCE returned an unexpected cosine distance: {distance}.");
        }

        await using (var schemaCommand = new SqlCommand("""
            SELECT COUNT(*)
            FROM sys.tables AS t
            INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            WHERE s.name = N'dbo' AND t.name = N'CourseChunks';
            """, connection)
        {
            CommandTimeout = options.SqlServer.CommandTimeoutSeconds
        })
        {
            var exists = Convert.ToInt32(await schemaCommand.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture) > 0;
            if (!exists)
                throw new InvalidOperationException("dbo.CourseChunks was not found. Run database/001_create_course_chunks.sql in the target database before starting Production mode.");
        }

        await using (var columnsCommand = new SqlCommand("""
            SELECT COUNT(DISTINCT name)
            FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.CourseChunks')
              AND name IN (N'RecordId', N'CourseCode', N'SourceTitle', N'Category', N'WeekNumber', N'Source', N'Content', N'Embedding', N'EmbeddingModel');
            """, connection)
        {
            CommandTimeout = options.SqlServer.CommandTimeoutSeconds
        })
        {
            var requiredColumnCount = Convert.ToInt32(await columnsCommand.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture);
            if (requiredColumnCount != 9)
                throw new InvalidOperationException($"dbo.CourseChunks is missing one or more required columns ({requiredColumnCount}/9 found). Re-run database/001_create_course_chunks.sql or migrate the table to the shipped schema.");
        }

        await using (var vectorSchemaCommand = new SqlCommand("""
            SELECT TYPE_NAME(user_type_id), vector_dimensions, vector_base_type
            FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.CourseChunks') AND name = N'Embedding';
            """, connection)
        {
            CommandTimeout = options.SqlServer.CommandTimeoutSeconds
        })
        await using (var vectorSchemaReader = await vectorSchemaCommand.ExecuteReaderAsync(cancellationToken))
        {
            if (!await vectorSchemaReader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("dbo.CourseChunks.Embedding was not found in SQL Server metadata.");

            var vectorTypeName = vectorSchemaReader.GetString(0);
            if (!vectorTypeName.Equals("vector", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"dbo.CourseChunks.Embedding must be SQL Server VECTOR, but its current type is '{vectorTypeName}'. Re-run database/001_create_course_chunks.sql or migrate the table.");
            if (vectorSchemaReader.IsDBNull(1) || vectorSchemaReader.IsDBNull(2))
                throw new InvalidOperationException("SQL Server did not expose vector dimension/base-type metadata for dbo.CourseChunks.Embedding.");
            var vectorDimensions = vectorSchemaReader.GetInt32(1);
            var vectorBaseType = vectorSchemaReader.GetByte(2);
            if (vectorDimensions != options.Embeddings.Dimensions)
                throw new InvalidOperationException($"dbo.CourseChunks.Embedding is VECTOR({vectorDimensions}), but the configured embedding model returns {options.Embeddings.Dimensions} dimensions. Recreate/migrate the table or configure one consistent dimension.");
            if (vectorBaseType != 0)
                throw new InvalidOperationException("dbo.CourseChunks.Embedding must use float32 (VECTOR(768) default). This application currently writes float32 embeddings.");
        }

        await using var corpusCommand = new SqlCommand("""
            SELECT COUNT_BIG(*) AS TotalCount,
                   SUM(CASE WHEN EmbeddingModel = @EmbeddingModel THEN CONVERT(bigint, 1) ELSE CONVERT(bigint, 0) END) AS CompatibleCount
            FROM dbo.CourseChunks;
            """, connection)
        {
            CommandTimeout = options.SqlServer.CommandTimeoutSeconds
        };
        corpusCommand.Parameters.Add("@EmbeddingModel", System.Data.SqlDbType.NVarChar, 128).Value = options.Embeddings.Provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase)
            ? $"openai:{options.Embeddings.Model}:dims{options.Embeddings.Dimensions}"
            : $"ollama:{options.Embeddings.Model}:dims{options.Embeddings.Dimensions}";

        await using var corpusReader = await corpusCommand.ExecuteReaderAsync(cancellationToken);
        if (!await corpusReader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("Unable to read CourseChunks corpus statistics.");
        var total = corpusReader.IsDBNull(0) ? 0L : corpusReader.GetInt64(0);
        var compatible = corpusReader.IsDBNull(1) ? 0L : corpusReader.GetInt64(1);

        var modelName = Convert.ToString(corpusCommand.Parameters["@EmbeddingModel"].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (requireCompatibleCorpus && total == 0)
            throw new InvalidOperationException("dbo.CourseChunks is empty. Ingest the real course corpus before using RAG search.");
        if (requireCompatibleCorpus && compatible == 0)
            throw new InvalidOperationException($"CourseChunks has {total} row(s), but none use embedding model '{modelName}'. Re-ingest the corpus with the currently configured embedding model and 768 dimensions.");

        var corpusStatus = total == 0
            ? "empty (ready for first ingestion)"
            : $"{total} row(s), {compatible} compatible with {modelName}";
        return $"SQL Server 2025 native VECTOR is ready. CourseChunks: {corpusStatus}.";
    }
}
