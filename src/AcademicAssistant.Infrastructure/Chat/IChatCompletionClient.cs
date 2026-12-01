namespace AcademicAssistant.Infrastructure.Chat;

public sealed record ChatApiMessage(string Role, string Content);

public interface IChatCompletionClient
{
    string ProviderName { get; }
    string ModelName { get; }
    Task<string> CompleteAsync(IReadOnlyList<ChatApiMessage> messages, CancellationToken cancellationToken = default);
}
