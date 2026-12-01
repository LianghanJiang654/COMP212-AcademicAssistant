using System.Text.Json;

namespace AcademicAssistant.Infrastructure.Configuration;

public sealed class AssistantIntegrationOptions
{
    public string Mode { get; set; } = "Demo";
    public SqlServerOptions SqlServer { get; set; } = new();
    public EmbeddingOptions Embeddings { get; set; } = new();
    public ChatOptions Chat { get; set; } = new();
    public SearchOptions Search { get; set; } = new();

    public bool IsProduction => Mode.Equals("Production", StringComparison.OrdinalIgnoreCase);

    public static AssistantIntegrationOptions Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        AssistantIntegrationOptions options;

        if (File.Exists(path))
        {
            var json = File.ReadAllText(path);
            options = JsonSerializer.Deserialize<AssistantIntegrationOptions>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new AssistantIntegrationOptions();
        }
        else
        {
            options = new AssistantIntegrationOptions();
        }

        // Environment variables take precedence over the local JSON file. Keep secrets
        // out of source control and out of the distributable ZIP.
        options.Mode = ReadEnvironment("ACADEMICASSISTANT_MODE", options.Mode);
        options.SqlServer.ConnectionString = ReadEnvironment("ACADEMICASSISTANT_SQL_CONNECTION_STRING", options.SqlServer.ConnectionString);
        options.Embeddings.Provider = ReadEnvironment("ACADEMICASSISTANT_EMBEDDINGS_PROVIDER", options.Embeddings.Provider);
        options.Embeddings.BaseUrl = ReadEnvironment("ACADEMICASSISTANT_EMBEDDINGS_BASE_URL", options.Embeddings.BaseUrl);
        options.Embeddings.Model = ReadEnvironment("ACADEMICASSISTANT_EMBEDDINGS_MODEL", options.Embeddings.Model);
        options.Embeddings.ApiKey = ReadEnvironment("ACADEMICASSISTANT_EMBEDDINGS_API_KEY", ReadEnvironment("OPENAI_API_KEY", options.Embeddings.ApiKey));
        options.Chat.Provider = ReadEnvironment("ACADEMICASSISTANT_CHAT_PROVIDER", options.Chat.Provider);
        options.Chat.BaseUrl = ReadEnvironment("ACADEMICASSISTANT_CHAT_BASE_URL", options.Chat.BaseUrl);
        options.Chat.Model = ReadEnvironment("ACADEMICASSISTANT_CHAT_MODEL", options.Chat.Model);
        options.Chat.ApiKey = ReadEnvironment("ACADEMICASSISTANT_CHAT_API_KEY", ReadEnvironment("OPENAI_API_KEY", options.Chat.ApiKey));

        if (int.TryParse(Environment.GetEnvironmentVariable("ACADEMICASSISTANT_VECTOR_DIMENSIONS"), out var dimensions))
            options.Embeddings.Dimensions = dimensions;
        if (double.TryParse(Environment.GetEnvironmentVariable("ACADEMICASSISTANT_MINIMUM_SIMILARITY"), out var threshold))
            options.Search.MinimumNormalizedSimilarity = threshold;

        options.Validate();
        return options;
    }

    public void Validate()
    {
        if (!Mode.Equals("Demo", StringComparison.OrdinalIgnoreCase) &&
            !Mode.Equals("Production", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Integration:Mode must be 'Demo' or 'Production'.");

        if (Embeddings.Dimensions != 768)
            throw new InvalidOperationException("This release ships database/001_create_course_chunks.sql with VECTOR(768). Set Embeddings:Dimensions to 768 so stored and query embeddings match the table schema.");
        if (!double.IsFinite(Search.MinimumNormalizedSimilarity) || Search.MinimumNormalizedSimilarity is < 0 or > 1)
            throw new InvalidOperationException("Search:MinimumNormalizedSimilarity must be a finite value between 0 and 1.");

        ValidateProvider(Embeddings.Provider, "Embeddings");
        ValidateProvider(Chat.Provider, "Chat");

        if (!IsProduction) return;

        if (string.IsNullOrWhiteSpace(SqlServer.ConnectionString))
            throw new InvalidOperationException("Production mode requires ACADEMICASSISTANT_SQL_CONNECTION_STRING or SqlServer:ConnectionString.");

        if (Embeddings.Provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(Embeddings.ApiKey))
            throw new InvalidOperationException("OpenAI embeddings require ACADEMICASSISTANT_EMBEDDINGS_API_KEY.");
        if (Chat.Provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(Chat.ApiKey))
            throw new InvalidOperationException("OpenAI chat requires ACADEMICASSISTANT_CHAT_API_KEY.");

        ValidateBaseUrl(Embeddings.BaseUrl, "Embeddings:BaseUrl");
        ValidateBaseUrl(Chat.BaseUrl, "Chat:BaseUrl");
        if (Embeddings.TimeoutSeconds is < 1 or > 600)
            throw new InvalidOperationException("Embeddings:TimeoutSeconds must be between 1 and 600.");
        if (Chat.TimeoutSeconds is < 1 or > 900)
            throw new InvalidOperationException("Chat:TimeoutSeconds must be between 1 and 900.");
        if (SqlServer.CommandTimeoutSeconds is < 1 or > 600)
            throw new InvalidOperationException("SqlServer:CommandTimeoutSeconds must be between 1 and 600.");
        if (Chat.MaximumHistoryMessages is < 0 or > 30)
            throw new InvalidOperationException("Chat:MaximumHistoryMessages must be between 0 and 30.");
        if (!double.IsFinite(Chat.Temperature) || Chat.Temperature is < 0 or > 2)
            throw new InvalidOperationException("Chat:Temperature must be a finite value between 0 and 2.");
        if (Search.MaximumTopK is < 1 or > 100)
            throw new InvalidOperationException("Search:MaximumTopK must be between 1 and 100.");

        if (string.IsNullOrWhiteSpace(Embeddings.Model) || Embeddings.Model.Length > 96)
            throw new InvalidOperationException("Embeddings:Model is required in Production mode and must be at most 96 characters.");
        if (string.IsNullOrWhiteSpace(Chat.Model) || Chat.Model.Length > 128)
            throw new InvalidOperationException("Chat:Model is required in Production mode and must be at most 128 characters.");
    }

    private static void ValidateProvider(string provider, string section)
    {
        if (!provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase) &&
            !provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{section}:Provider must be 'Ollama' or 'OpenAI'.");
    }

    private static void ValidateBaseUrl(string value, string settingName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException($"{settingName} must be an absolute HTTP or HTTPS URL.");
    }

    private static string ReadEnvironment(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
}

public sealed class SqlServerOptions
{
    public string ConnectionString { get; set; } = string.Empty;
    public int CommandTimeoutSeconds { get; set; } = 45;
}

public sealed class EmbeddingOptions
{
    public string Provider { get; set; } = "Ollama";
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "nomic-embed-text";
    public string ApiKey { get; set; } = string.Empty;
    public int Dimensions { get; set; } = 768;
    public int TimeoutSeconds { get; set; } = 90;
}

public sealed class ChatOptions
{
    public string Provider { get; set; } = "Ollama";
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "qwen2.5:7b";
    public string ApiKey { get; set; } = string.Empty;
    public double Temperature { get; set; } = 0.2;
    public int TimeoutSeconds { get; set; } = 180;
    public int MaximumHistoryMessages { get; set; } = 12;
}

public sealed class SearchOptions
{
    /// <summary>Positive cosine relevance: max(0, 1 - SQL Server cosine distance).</summary>
    public double MinimumNormalizedSimilarity { get; set; } = 0.55;
    public int MaximumTopK { get; set; } = 20;
}
