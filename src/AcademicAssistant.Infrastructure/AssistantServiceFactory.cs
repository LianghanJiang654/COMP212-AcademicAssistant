using System.Net.Http.Headers;
using AcademicAssistant.Core.Services;
using AcademicAssistant.Infrastructure.Chat;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;
using AcademicAssistant.Infrastructure.Search;

namespace AcademicAssistant.Infrastructure;

public sealed class AssistantServiceBundle : IDisposable
{
    private readonly HttpClient _embeddingHttpClient;
    private readonly HttpClient _chatHttpClient;

    internal AssistantServiceBundle(
        HttpClient embeddingHttpClient,
        HttpClient chatHttpClient,
        ICourseSearchService searchService,
        IAnswerService answerService)
    {
        _embeddingHttpClient = embeddingHttpClient;
        _chatHttpClient = chatHttpClient;
        SearchService = searchService;
        AnswerService = answerService;
    }

    public ICourseSearchService SearchService { get; }
    public IAnswerService AnswerService { get; }

    public void Dispose()
    {
        _embeddingHttpClient.Dispose();
        _chatHttpClient.Dispose();
    }
}

public static class AssistantServiceFactory
{
    public static AssistantServiceBundle CreateProduction(AssistantIntegrationOptions options)
    {
        options.Validate();
        if (!options.IsProduction)
            throw new InvalidOperationException("Production services can only be created when Integration:Mode is Production.");

        var embeddingHttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(options.Embeddings.TimeoutSeconds)
        };
        var chatHttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(options.Chat.TimeoutSeconds)
        };

        try
        {
            var embeddingService = CreateEmbeddingService(options, embeddingHttpClient);
            var chatClient = CreateChatCompletionClient(options, chatHttpClient);
            var search = new SqlServerVectorSearchService(options, embeddingService);
            var answer = new ProductionAnswerService(chatClient, options.Chat);
            return new AssistantServiceBundle(embeddingHttpClient, chatHttpClient, search, answer);
        }
        catch
        {
            embeddingHttpClient.Dispose();
            chatHttpClient.Dispose();
            throw;
        }
    }

    public static IEmbeddingService CreateEmbeddingService(AssistantIntegrationOptions options, HttpClient httpClient)
        => options.Embeddings.Provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase)
            ? new OpenAiEmbeddingService(httpClient, options.Embeddings)
            : new OllamaEmbeddingService(httpClient, options.Embeddings);

    public static IChatCompletionClient CreateChatCompletionClient(AssistantIntegrationOptions options, HttpClient httpClient)
        => options.Chat.Provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase)
            ? new OpenAiChatCompletionClient(httpClient, options.Chat)
            : new OllamaChatCompletionClient(httpClient, options.Chat);
}
