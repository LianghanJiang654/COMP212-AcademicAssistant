using AcademicAssistant.Core.Models;

namespace AcademicAssistant.Core.Services;

public sealed record AnswerResult(
    string Answer,
    IReadOnlyList<SourceCitation> Citations,
    bool HasSufficientEvidence);

public interface IAnswerService
{
    Task<AnswerResult> AnswerAsync(
        string question,
        bool useRag,
        IReadOnlyList<CourseChunk> evidence,
        IReadOnlyList<ChatMessage>? conversationHistory = null,
        CancellationToken cancellationToken = default);
}
