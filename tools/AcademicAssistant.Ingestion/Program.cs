using System.Net.Http;
using System.Text.Json;
using AcademicAssistant.IngestionTool;
using AcademicAssistant.Infrastructure;
using AcademicAssistant.Infrastructure.Chat;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Diagnostics;
using AcademicAssistant.Infrastructure.Embeddings;
using AcademicAssistant.Infrastructure.Ingestion;

static void PrintUsage()
{
    Console.WriteLine("Academic Assistant integration tool (.NET 10)");
    Console.WriteLine();
    Console.WriteLine("Check SQL Server 2025, VECTOR_DISTANCE, schema and provider endpoints:");
    Console.WriteLine(@"  dotnet run --project .\tools\AcademicAssistant.Ingestion -- --check");
    Console.WriteLine();
    Console.WriteLine("Require a populated corpus matching the configured embedding model:");
    Console.WriteLine(@"  dotnet run --project .\tools\AcademicAssistant.Ingestion -- --check-corpus");
    Console.WriteLine();
    Console.WriteLine("Import real, pre-chunked course records from JSON Lines:");
    Console.WriteLine(@"  dotnet run --project .\tools\AcademicAssistant.Ingestion -- --ingest .\data\course-chunks.jsonl");
    Console.WriteLine();
    Console.WriteLine("Run one request through the Agent Framework agent (tools: search, grade, resources) and print the tool calls:");
    Console.WriteLine(@"  dotnet run --project .\tools\AcademicAssistant.Ingestion -- --agent ""What is MVVM and which week covers it?""");
    Console.WriteLine();
    Console.WriteLine("Set Mode=Production and configure the SQL connection/provider settings first.");
}

if (args.Length == 0 || args[0] is "--help" or "-h")
{
    PrintUsage();
    return 0;
}

try
{
    var options = AssistantIntegrationOptions.Load();
    // The ingestion tool always uses production endpoints; it must never silently write to demo data.
    if (!options.IsProduction)
        throw new InvalidOperationException("Set Mode to Production or ACADEMICASSISTANT_MODE=Production before running SQL/provider integration commands.");
    if (string.IsNullOrWhiteSpace(options.SqlServer.ConnectionString))
        throw new InvalidOperationException("Set ACADEMICASSISTANT_SQL_CONNECTION_STRING before running this tool.");

    using var embeddingHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(options.Embeddings.TimeoutSeconds) };
    using var chatHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(options.Chat.TimeoutSeconds) };
    var embeddingService = AssistantServiceFactory.CreateEmbeddingService(options, embeddingHttpClient);
    var chatClient = AssistantServiceFactory.CreateChatCompletionClient(options, chatHttpClient);
    var diagnostics = new SqlServerDiagnostics(options);

    switch (args[0].ToLowerInvariant())
    {
        case "--check":
        case "--check-corpus":
        {
            var requireCorpus = args[0].Equals("--check-corpus", StringComparison.OrdinalIgnoreCase);
            Console.WriteLine(await diagnostics.CheckAsync(requireCorpus));
            var embedding = await embeddingService.EmbedAsync("Academic Assistant integration health check.");
            Console.WriteLine($"Embedding provider ready: {embeddingService.ModelName} · {embedding.Length} dimensions.");
            var answer = await chatClient.CompleteAsync([new ChatApiMessage("user", "Reply with exactly: READY")]);
            Console.WriteLine($"Chat provider ready: {chatClient.ProviderName}/{chatClient.ModelName} · response: {answer[..Math.Min(answer.Length, 100)]}");
            Console.WriteLine("All configured SQL/vector/provider health checks completed successfully.");
            return 0;
        }
        case "--ingest":
        {
            if (args.Length < 2)
                throw new ArgumentException("Missing JSONL file path. Usage: --ingest <path-to-jsonl>");
            var inputPath = Path.GetFullPath(args[1]);
            if (!File.Exists(inputPath))
                throw new FileNotFoundException("JSONL input file was not found.", inputPath);

            Console.WriteLine(await diagnostics.CheckAsync());
            var store = new SqlServerCourseChunkStore(options);
            var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var imported = 0;
            var lineNumber = 0;
            foreach (var line in await File.ReadAllLinesAsync(inputPath))
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                var document = JsonSerializer.Deserialize<CourseChunkDocument>(line, jsonOptions)
                    ?? throw new InvalidDataException($"Line {lineNumber}: JSON record was empty.");
                document.Validate();
                var vector = await embeddingService.EmbedAsync(document.ToEmbeddingText());
                await store.UpsertAsync(document, vector, embeddingService.ModelName);
                imported++;
                Console.WriteLine($"[{imported}] Indexed {document.RecordId} · {document.CourseCode} · Week {document.WeekNumber}");
            }

            if (imported == 0)
                throw new InvalidDataException("The input file contained no course chunks. No records were imported.");

            Console.WriteLine($"Import complete. {imported} course chunk(s) inserted or updated.");
            Console.WriteLine(await diagnostics.CheckAsync(requireCompatibleCorpus: true));
            return 0;
        }
        case "--search":
            return await SearchCommand.RunAsync(args, options, embeddingService);
        case "--agent":
            return await AgentCommand.RunAsync(args, options, embeddingService);
        case "--benchmark":
            return await RetrievalBenchmark.RunAsync(args, options, embeddingService);
        default:
            PrintUsage();
            return 2;
    }
}
catch (Exception exception)
{
    Console.Error.WriteLine($"ERROR: {exception.Message}");
    return 1;
}
