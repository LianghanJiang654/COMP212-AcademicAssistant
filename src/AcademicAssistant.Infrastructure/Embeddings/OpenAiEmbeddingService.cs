using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AcademicAssistant.Infrastructure.Configuration;

namespace AcademicAssistant.Infrastructure.Embeddings;

public sealed class OpenAiEmbeddingService(HttpClient httpClient, EmbeddingOptions options) : IEmbeddingService
{
    public string ModelName => $"openai:{options.Model}:dims{options.Dimensions}";
    public int Dimensions => options.Dimensions;

    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Text to embed cannot be empty.", nameof(text));

        using var request = new HttpRequestMessage(HttpMethod.Post,
            OllamaEmbeddingService.BuildEndpoint(options.BaseUrl, "embeddings"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        request.Content = JsonContent.Create(new
        {
            model = options.Model,
            input = text,
            encoding_format = "float",
            dimensions = options.Dimensions
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"OpenAI embedding request failed ({(int)response.StatusCode}): {body}");

        using var document = JsonDocument.Parse(body);
        var vector = document.RootElement.GetProperty("data")[0].GetProperty("embedding")
            .EnumerateArray().Select(value => value.GetSingle()).ToArray();
        OllamaEmbeddingService.ValidateDimensions(vector, options.Dimensions);
        return vector;
    }
}
