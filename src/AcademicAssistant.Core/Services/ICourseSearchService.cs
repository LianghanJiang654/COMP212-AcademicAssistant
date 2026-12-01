using AcademicAssistant.Core.Models;

namespace AcademicAssistant.Core.Services;

public interface ICourseSearchService
{
    Task<IReadOnlyList<CourseChunk>> SearchAsync(
        string query,
        string courseCode,
        int topK,
        CancellationToken cancellationToken = default);
}
