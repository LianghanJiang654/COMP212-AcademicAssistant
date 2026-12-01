using System.Net.Http.Json;
using System.Text.Json;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;

namespace AcademicAssistant.Infrastructure.Chat;

public sealed class OllamaChatCompletionClient(HttpClient httpClient, ChatOptions options) : IChatCompletionClient
{
    public string ProviderName => "Ollama";
    public string ModelName => options.Model;

    public async Task<string> CompleteAsync(IReadOnlyList<ChatApiMessage> messages, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            OllamaEmbeddingService.BuildEndpoint(options.BaseUrl, "api/chat"),
            new
            {
                model = options.Model,
                messages = messages.Select(message => new { role = message.Role, content = message.Content }).ToArray(),
                stream = false,
                options = new { temperature = options.Temperature }
            }, cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Ollama chat request failed ({(int)response.StatusCode}): {body}");

        using var document = JsonDocument.Parse(body);
        var answer = document.RootElement.GetProperty("message").GetProperty("content").GetString();
        return RequireAnswer(answer, "Ollama");
    }

    internal static string RequireAnswer(string? answer, string provider)
    {
        if (string.IsNullOrWhiteSpace(answer))
            throw new InvalidOperationException($"{provider} returned an empty assistant message.");
        return answer.Trim();
    }
}
