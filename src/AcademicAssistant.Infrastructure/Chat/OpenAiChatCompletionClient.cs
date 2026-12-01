using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;

namespace AcademicAssistant.Infrastructure.Chat;

public sealed class OpenAiChatCompletionClient(HttpClient httpClient, ChatOptions options) : IChatCompletionClient
{
    public string ProviderName => "OpenAI";
    public string ModelName => options.Model;

    public async Task<string> CompleteAsync(IReadOnlyList<ChatApiMessage> messages, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            OllamaEmbeddingService.BuildEndpoint(options.BaseUrl, "chat/completions"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        request.Content = JsonContent.Create(new
        {
            model = options.Model,
            messages = messages.Select(message => new { role = message.Role, content = message.Content }).ToArray(),
            temperature = options.Temperature,
            stream = false
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"OpenAI chat request failed ({(int)response.StatusCode}): {body}");

        using var document = JsonDocument.Parse(body);
        var answer = document.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        return OllamaChatCompletionClient.RequireAnswer(answer, "OpenAI");
    }
}
