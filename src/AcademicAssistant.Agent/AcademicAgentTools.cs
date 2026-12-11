using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;
using Microsoft.Extensions.AI;

namespace AcademicAssistant.Agent;

/// <summary>
/// The three C# tools exposed to the agent. Each one validates its input, delegates to the real Core/Infrastructure
/// service (vector search, grade calculator, learning resources), records what it did in <see cref="ToolTrace"/>,
/// and returns a <see cref="ToolResult{T}"/> instead of throwing so the model can explain failures.
/// </summary>
public sealed class AcademicAgentTools(
    ICourseSearchService searchService,
    GradeCalculator gradeCalculator,
    LearningResourceService learningResources,
    ToolTrace? trace = null,
    string defaultCourseCode = "COMP212")
{
    public ToolTrace Trace { get; } = trace ?? new ToolTrace();

    public async Task<ToolResult<IReadOnlyList<SearchHit>>> SearchCourseMaterialsAsync(
        string query, string courseCode, int topK)
    {
        var args = $"query=\"{Shorten(query)}\", courseCode=\"{courseCode}\", topK={topK}";
        if (string.IsNullOrWhiteSpace(query))
            return Fail<IReadOnlyList<SearchHit>>("SearchCourseMaterials", args, "INVALID_QUERY", "Search query cannot be empty.");
        if (query.Length > 4000)
            return Fail<IReadOnlyList<SearchHit>>("SearchCourseMaterials", args, "INVALID_QUERY", "Search query cannot exceed 4000 characters.");
        if (topK is < 1 or > 20)
            return Fail<IReadOnlyList<SearchHit>>("SearchCourseMaterials", args, "INVALID_TOP_K", "topK must be between 1 and 20.");

        try
        {
            var course = string.IsNullOrWhiteSpace(courseCode) ? defaultCourseCode : courseCode.Trim();
            var chunks = await searchService.SearchAsync(query.Trim(), course, topK);
            Trace.AddEvidence(chunks);
            var hits = chunks.Select(c => new SearchHit(
                c.RecordId, c.CourseCode, c.SourceTitle, c.Category, c.WeekNumber,
                Math.Round(c.Similarity, 3), c.Content, c.Source)).ToList();
            Trace.AddCall(new("SearchCourseMaterials", args, true,
                hits.Count == 0 ? "0 matches above the similarity threshold" : $"{hits.Count} match(es): {string.Join(", ", hits.Select(h => h.RecordId))}"));
            return ToolResult<IReadOnlyList<SearchHit>>.Ok(hits);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Fail<IReadOnlyList<SearchHit>>("SearchCourseMaterials", args, "SEARCH_FAILED", $"Course search failed: {exception.GetType().Name}");
        }
    }

    public ToolResult<GradeCalculationResult> CalculateGrade(
        IReadOnlyList<GradeItem> completedWork, double remainingWeight, double targetGrade)
    {
        var args = $"items={completedWork?.Count ?? 0}, remainingWeight={remainingWeight}, targetGrade={targetGrade}";
        if (completedWork is null)
            return Fail<GradeCalculationResult>("CalculateGrade", args, "INVALID_GRADE_INPUT", "Completed work is required.");
        try
        {
            var items = completedWork.Select(i => new AssessmentItem
            {
                Name = i.Name,
                Score = i.EarnedPercent,
                Weight = i.WeightPercent
            }).ToList();
            var result = gradeCalculator.CalculateGrade(items, remainingWeight, targetGrade);
            Trace.AddCall(new("CalculateGrade", args, true,
                result.RequiredRemainingScore is { } required
                    ? $"required {required:0.##}% on remaining work; achievable={result.IsTargetAchievable}"
                    : "no remaining work"));
            return ToolResult<GradeCalculationResult>.Ok(result);
        }
        catch (ArgumentException exception)
        {
            return Fail<GradeCalculationResult>("CalculateGrade", args, "INVALID_GRADE_INPUT", exception.Message);
        }
    }

    public async Task<ToolResult<IReadOnlyList<LearningResource>>> FindLearningResourcesAsync(
        string topic, string difficultyLevel)
    {
        var args = $"topic=\"{Shorten(topic)}\", difficultyLevel=\"{difficultyLevel}\"";
        try
        {
            var resources = await learningResources.FindLearningResourcesAsync(topic, difficultyLevel);
            Trace.AddCall(new("FindLearningResources", args, true, $"{resources.Count} resource(s)"));
            return ToolResult<IReadOnlyList<LearningResource>>.Ok(resources);
        }
        catch (ArgumentException exception)
        {
            return Fail<IReadOnlyList<LearningResource>>("FindLearningResources", args, "INVALID_RESOURCE_REQUEST", exception.Message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Fail<IReadOnlyList<LearningResource>>("FindLearningResources", args, "RESOURCE_LOOKUP_FAILED", $"Learning-resource lookup failed: {exception.GetType().Name}");
        }
    }

    /// <summary>Registers the three tools with Microsoft.Extensions.AI so Microsoft Agent Framework can call them.</summary>
    public IList<AITool> CreateTools() => new List<AITool>
    {
        AIFunctionFactory.Create(
            (IReadOnlyList<GradeItem> completedWork, double remainingWeight, double targetGrade) =>
                CalculateGrade(completedWork, remainingWeight, targetGrade),
            name: "CalculateGrade",
            description: "Validates assessment weights and calculates the average on completed work and the score needed on the remaining work to reach a target grade. All values are percentages from 0 to 100."),
        AIFunctionFactory.Create(
            (string topic, string difficultyLevel) => FindLearningResourcesAsync(topic, difficultyLevel),
            name: "FindLearningResources",
            description: "Finds approved learning resources for a topic. difficultyLevel must be Beginner, Intermediate, Advanced or All."),
        AIFunctionFactory.Create(
            (string query, string courseCode, int topK) => SearchCourseMaterialsAsync(query, courseCode, topK),
            name: "SearchCourseMaterials",
            description: "Searches the course materials (outline, evaluation scheme, lecture slides) by meaning and returns the best matching records with RecordId, source title, week and similarity. courseCode such as COMP212; topK 1 to 20.")
    };

    private ToolResult<T> Fail<T>(string tool, string args, string code, string message)
    {
        Trace.AddCall(new(tool, args, false, $"{code}: {message}"));
        return ToolResult<T>.Fail(code, message);
    }

    private static string Shorten(string? text)
        => string.IsNullOrEmpty(text) ? "" : text.Length <= 60 ? text : text[..60] + "…";
}
