using System.Net.Http.Json;
using System.Text.Json;
using AcademicAssistant.Infrastructure.Configuration;

namespace AcademicAssistant.Infrastructure.Embeddings;

public sealed class OllamaEmbeddingService(HttpClient httpClient, EmbeddingOptions options) : IEmbeddingService
{
    public string ModelName => $"ollama:{options.Model}:dims{options.Dimensions}";
    public int Dimensions => options.Dimensions;

    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Text to embed cannot be empty.", nameof(text));

        var endpoint = BuildEndpoint(options.BaseUrl, "api/embed");
        using var response = await httpClient.PostAsJsonAsync(endpoint, new
        {
            model = options.Model,
            input = text,
            truncate = false,
            keep_alive = "5m"
        }, cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Ollama embedding request failed ({(int)response.StatusCode}): {body}");

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("embeddings", out var embeddings) ||
            embeddings.ValueKind != JsonValueKind.Array || embeddings.GetArrayLength() == 0)
            throw new InvalidOperationException("Ollama /api/embed did not return an embeddings array.");

        var vector = embeddings[0].EnumerateArray().Select(value => value.GetSingle()).ToArray();
        ValidateDimensions(vector);
        return vector;
    }

    internal static Uri BuildEndpoint(string baseUrl, string path)
        => new($"{baseUrl.TrimEnd('/')}/{path}", UriKind.Absolute);

    internal static void ValidateDimensions(float[] vector, int expectedDimensions)
    {
        if (vector.Length != expectedDimensions)
            throw new InvalidOperationException(
                $"Embedding dimension mismatch. The model returned {vector.Length} dimensions, but SQL Server is configured for VECTOR({expectedDimensions}). " +
                "Use the same embedding model and dimension for every indexed document and every query.");
        if (vector.Any(value => !float.IsFinite(value)))
            throw new InvalidOperationException("Embedding contains a non-finite value.");
    }

    private void ValidateDimensions(float[] vector) => ValidateDimensions(vector, options.Dimensions);
}
