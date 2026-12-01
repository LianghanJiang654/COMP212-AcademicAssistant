namespace AcademicAssistant.Infrastructure.Embeddings;

public interface IEmbeddingService
{
    string ModelName { get; }
    int Dimensions { get; }
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default);
}
