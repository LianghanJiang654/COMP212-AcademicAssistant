using System.Net;
using System.Text;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Infrastructure.Chat;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static HttpClient Client(string json, Action<HttpRequestMessage>? inspect = null)
    => new(new FakeHandler(json, inspect));

var ollamaEmbeddingOptions = new EmbeddingOptions
{
    BaseUrl = "http://localhost:11434",
    Model = "nomic-embed-text",
    Dimensions = 3
};
using (var client = Client("""{"embeddings":[[0.1,0.2,0.3]]}"""))
{
    var service = new OllamaEmbeddingService(client, ollamaEmbeddingOptions);
    var vector = await service.EmbedAsync("unit test");
    Assert(vector.Length == 3 && Math.Abs(vector[2] - 0.3f) < 0.0001f, "Ollama embedding response was not parsed correctly.");
}
Console.WriteLine("PASS: Ollama /api/embed adapter parses and validates returned dimensions");

var openAiEmbeddingOptions = new EmbeddingOptions
{
    BaseUrl = "https://api.openai.com/v1",
    ApiKey = "test-key",
    Model = "text-embedding-3-small",
    Dimensions = 3
};
using (var client = Client("""{"data":[{"embedding":[0.4,0.5,0.6]}]}""", request =>
{
    Assert(request.RequestUri!.AbsolutePath.EndsWith("/embeddings", StringComparison.Ordinal), "OpenAI embedding endpoint path is incorrect.");
    Assert(request.Headers.Authorization?.Scheme == "Bearer", "OpenAI embedding request did not use Bearer authentication.");
}))
{
    var service = new OpenAiEmbeddingService(client, openAiEmbeddingOptions);
    var vector = await service.EmbedAsync("unit test");
    Assert(vector.Length == 3 && Math.Abs(vector[0] - 0.4f) < 0.0001f, "OpenAI embedding response was not parsed correctly.");
}
Console.WriteLine("PASS: OpenAI /embeddings adapter sends auth and parses dimensions");

var chatOptions = new ChatOptions { BaseUrl = "http://localhost:11434", Model = "qwen2.5:7b" };
using (var client = Client("""{"message":{"role":"assistant","content":"Ollama answer"}}""", request =>
{
    Assert(request.RequestUri!.AbsolutePath.EndsWith("/api/chat", StringComparison.Ordinal), "Ollama chat endpoint path is incorrect.");
}))
{
    var service = new OllamaChatCompletionClient(client, chatOptions);
    var answer = await service.CompleteAsync([new ChatApiMessage("user", "Hello")]);
    Assert(answer == "Ollama answer", "Ollama chat content was not parsed correctly.");
}
Console.WriteLine("PASS: Ollama /api/chat adapter parses non-streaming completion");

var openAiChatOptions = new ChatOptions { BaseUrl = "https://api.openai.com/v1", ApiKey = "test-key", Model = "gpt-4o-mini" };
using (var client = Client("""{"choices":[{"message":{"role":"assistant","content":"OpenAI answer"}}]}""", request =>
{
    Assert(request.RequestUri!.AbsolutePath.EndsWith("/chat/completions", StringComparison.Ordinal), "OpenAI chat endpoint path is incorrect.");
    Assert(request.Headers.Authorization?.Scheme == "Bearer", "OpenAI chat request did not use Bearer authentication.");
}))
{
    var service = new OpenAiChatCompletionClient(client, openAiChatOptions);
    var answer = await service.CompleteAsync([new ChatApiMessage("user", "Hello")]);
    Assert(answer == "OpenAI answer", "OpenAI chat content was not parsed correctly.");
}
Console.WriteLine("PASS: OpenAI chat-completions adapter sends auth and parses response");

var fakeChat = new FakeChatClient();
var answerService = new ProductionAnswerService(fakeChat, new ChatOptions { MaximumHistoryMessages = 6 });
var chunk = new CourseChunk("COMP212", "Week 6 LINQ Notes", "Lecture", 6,
    "Where filters a sequence by a condition.", .92, "COMP212-W06-LINQ-001", "Week 6 lecture notes");
var ragResult = await answerService.AnswerAsync("Explain Where", true, [chunk]);
Assert(ragResult.HasSufficientEvidence && ragResult.Citations.Count == 1 &&
       ragResult.Citations[0].RecordId == chunk.RecordId,
    "Production RAG answer must return traceable citations from exactly the supplied evidence.");
Assert(fakeChat.LastMessages.Any(message => message.Role == "system" && message.Content.Contains(chunk.RecordId, StringComparison.Ordinal)),
    "Production RAG request did not pass retrieved evidence to the LLM.");
var plainResult = await answerService.AnswerAsync("Explain Where", false, [chunk]);
Assert(plainResult.Citations.Count == 0 && !plainResult.HasSufficientEvidence &&
       !fakeChat.LastMessages.Any(message => message.Content.Contains(chunk.RecordId, StringComparison.Ordinal)),
    "Production non-RAG request must not pass or cite course evidence.");
Console.WriteLine("PASS: production answer adapter isolates RAG evidence and exact citations");

var abstainingChat = new FakeChatClient("I don't have sufficient course evidence to answer that question.");
var abstainingService = new ProductionAnswerService(abstainingChat, new ChatOptions());
var abstainingResult = await abstainingService.AnswerAsync("What is the course late penalty?", true, [chunk]);
Assert(!abstainingResult.HasSufficientEvidence && abstainingResult.Citations.Count == 0,
    "A model abstention must not be marked as a grounded answer or receive source citations.");
Console.WriteLine("PASS: model abstention is not mislabeled as a grounded citation-backed answer");

var history = new[]
{
    new ChatMessage("You", "How does LINQ Where filter students?", DateTime.Now),
    new ChatMessage("Assistant", "It filters a sequence.", DateTime.Now),
    new ChatMessage("You", "Give me an example.", DateTime.Now)
};
await answerService.AnswerAsync("Give me an example.", false, Array.Empty<CourseChunk>(), history);
Assert(fakeChat.LastMessages.Any(message => message.Content.Contains("How does LINQ Where filter students?", StringComparison.Ordinal)),
    "Production chat adapter did not preserve prior user context.");
Console.WriteLine("PASS: production chat adapter forwards prior conversation turns");

var mixedModeHistory = new[]
{
    new ChatMessage("You", "Explain the Week 6 LINQ notes.", DateTime.Now),
    new ChatMessage("Assistant", "Private retrieved course evidence: COMP212-W06-LINQ-001", DateTime.Now, UsesRetrievedEvidence: true),
    new ChatMessage("You", "What is a List<T>?", DateTime.Now)
};
await answerService.AnswerAsync("What is a List<T>?", false, Array.Empty<CourseChunk>(), mixedModeHistory);
Assert(!fakeChat.LastMessages.Any(message => message.Content.Contains("COMP212-W06-LINQ-001", StringComparison.Ordinal)),
    "A Non-RAG answer must not inherit a prior RAG assistant message as model context.");
Console.WriteLine("PASS: switching to Non-RAG removes prior retrieved assistant content from model history");

Console.WriteLine("All provider contract tests passed. SQL Server connectivity requires a configured SQL Server 2025 instance.");

sealed class FakeHandler(string responseJson, Action<HttpRequestMessage>? inspect = null) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        inspect?.Invoke(request);
        if (request.Content is not null)
            _ = await request.Content.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };
    }
}

sealed class FakeChatClient(string response = "A generated test answer.") : IChatCompletionClient
{
    public string ProviderName => "Fake";
    public string ModelName => "fake-model";
    public IReadOnlyList<ChatApiMessage> LastMessages { get; private set; } = Array.Empty<ChatApiMessage>();

    public Task<string> CompleteAsync(IReadOnlyList<ChatApiMessage> messages, CancellationToken cancellationToken = default)
    {
        LastMessages = messages.ToArray();
        return Task.FromResult(response);
    }
}
