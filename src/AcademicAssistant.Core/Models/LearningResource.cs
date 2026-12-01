namespace AcademicAssistant.Core.Models;

public sealed record LearningResource(
    int ResourceId,
    string Title,
    string Topic,
    string DifficultyLevel,
    string Url,
    string Summary,
    string? CourseCode = null);
