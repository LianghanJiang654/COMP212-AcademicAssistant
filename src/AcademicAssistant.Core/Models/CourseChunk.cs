namespace AcademicAssistant.Core.Models;

/// <summary>
/// A course-material chunk returned by the active search adapter.
/// Similarity is a demo relevance score in the local adapter; production adapters
/// populate it with positive cosine relevance on a 0..1 display scale (not a probability).
/// </summary>
public sealed record CourseChunk(
    string CourseCode,
    string SourceTitle,
    string Category,
    int WeekNumber,
    string Content,
    double Similarity,
    string RecordId = "",
    string Source = "Sample course index");
