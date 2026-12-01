namespace AcademicAssistant.Core.Models;

/// <summary>A citation that points to one exact retrieved course chunk.</summary>
public sealed record SourceCitation(
    string RecordId,
    string CourseCode,
    string SourceTitle,
    int WeekNumber,
    string Source)
{
    public string DisplayText => WeekNumber > 0
        ? $"{CourseCode} · {SourceTitle} · Week {WeekNumber} · ID {RecordId}"
        : $"{CourseCode} · {SourceTitle} · ID {RecordId}";

    public bool IsTraceable =>
        !string.IsNullOrWhiteSpace(RecordId) &&
        !string.IsNullOrWhiteSpace(CourseCode) &&
        !string.IsNullOrWhiteSpace(SourceTitle) &&
        !string.IsNullOrWhiteSpace(Source);
}
