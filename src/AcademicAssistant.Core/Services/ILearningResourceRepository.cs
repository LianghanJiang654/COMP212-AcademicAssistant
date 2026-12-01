using AcademicAssistant.Core.Models;

namespace AcademicAssistant.Core.Services;

/// <summary>Implemented against the group's SQL Server resource table during integration.</summary>
public interface ILearningResourceRepository
{
    Task<IReadOnlyList<LearningResource>> SearchAsync(
        string topic,
        string difficultyLevel,
        int topK = 5,
        CancellationToken cancellationToken = default);
}
