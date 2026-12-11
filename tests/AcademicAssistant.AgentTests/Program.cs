using AcademicAssistant.Agent;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var trace = new ToolTrace();
var search = new FakeSearch();
var tools = new AcademicAgentTools(
    search,
    new GradeCalculator(),
    new LearningResourceService(new InMemoryLearningResourceRepository()),
    trace);

// 1. The agent is given exactly the three required tools.
var names = tools.CreateTools().Select(t => t.Name).OrderBy(n => n).ToArray();
Assert(names.SequenceEqual(new[] { "CalculateGrade", "FindLearningResources", "SearchCourseMaterials" }), "Registered tools: " + string.Join(", ", names));
Console.WriteLine("PASS: three tools registered (CalculateGrade, FindLearningResources, SearchCourseMaterials)");

// 2. Grade tool: Midterm 82% x 30 + Assignments 88% x 50 = 68.6 points; 85 target with 20% left needs 82.0%.
var grade = tools.CalculateGrade(
    new[] { new GradeItem("Midterm", 82, 30), new GradeItem("Assignments", 88, 50) }, 20, 85);
Assert(grade.Succeeded && grade.Value is not null, "grade should succeed");
Assert(Math.Abs((grade.Value!.RequiredRemainingScore ?? -1) - 82.0) < 0.01, $"required score was {grade.Value.RequiredRemainingScore}");
Assert(grade.Value.IsTargetAchievable, "target should be achievable");
Console.WriteLine("PASS: CalculateGrade returns the required remaining score (82.00%)");

// 3. Grade tool: invalid input becomes a structured error, not an exception.
var badGrade = tools.CalculateGrade(new[] { new GradeItem("Lab", 150, 10) }, 20, 85);
Assert(!badGrade.Succeeded && badGrade.Error?.Code == "INVALID_GRADE_INPUT", "score over 100 must fail");
var badWeights = tools.CalculateGrade(new[] { new GradeItem("Lab", 80, 90) }, 50, 85);
Assert(!badWeights.Succeeded, "completed + remaining weight over 100 must fail");
Console.WriteLine("PASS: CalculateGrade rejects invalid scores and weights with a structured error");

// 4. Learning resources.
var linq = await tools.FindLearningResourcesAsync("LINQ", "Beginner");
Assert(linq.Succeeded && linq.Value!.Count >= 1 && linq.Value.All(r => r.Url.StartsWith("https://")), "LINQ beginner resources");
var badDifficulty = await tools.FindLearningResourcesAsync("LINQ", "Expert");
Assert(!badDifficulty.Succeeded && badDifficulty.Error?.Code == "INVALID_RESOURCE_REQUEST", "unknown difficulty must fail");
Console.WriteLine("PASS: FindLearningResources returns https links and rejects an unknown difficulty");

// 5. Search tool validates input, defaults the course, and records evidence.
var empty = await tools.SearchCourseMaterialsAsync("  ", "COMP212", 3);
Assert(!empty.Succeeded && empty.Error?.Code == "INVALID_QUERY", "empty query must fail");
var badTop = await tools.SearchCourseMaterialsAsync("MVVM", "COMP212", 0);
Assert(!badTop.Succeeded && badTop.Error?.Code == "INVALID_TOP_K", "topK 0 must fail");
trace.Clear();
var found = await tools.SearchCourseMaterialsAsync("What is MVVM?", "", 3);
Assert(found.Succeeded && found.Value!.Count == 2, "two hits expected");
Assert(search.LastCourse == "COMP212", "empty course must default to COMP212, was " + search.LastCourse);
Assert(trace.Evidence.Count == 2 && trace.Calls.Single().Tool == "SearchCourseMaterials", "trace must record call and evidence");
Console.WriteLine("PASS: SearchCourseMaterials validates input, defaults the course and records evidence");

// 6. AgentAnswerService: citations come from retrieved rows; RAG off bypasses the agent.
var inner = new FakeInner();
var service = new AgentAnswerService(inner, async (prompt, ct) =>
{
    await tools.SearchCourseMaterialsAsync("What is MVVM?", "COMP212", 3);
    return "MVVM separates the view from the logic.";
}, trace);
var ragOn = await service.AnswerAsync("What is MVVM?", true, Array.Empty<CourseChunk>());
Assert(ragOn.HasSufficientEvidence && ragOn.Citations.Select(c => c.RecordId).OrderBy(x => x).SequenceEqual(new[] { "COMP212-W06-MVVM-001", "COMP212-W06-MVVM-002" }), "citations from search results");
Assert(!inner.Called, "RAG on must not use the plain answer service");
var ragOff = await service.AnswerAsync("What is MVVM?", false, Array.Empty<CourseChunk>());
Assert(inner.Called && ragOff.Answer == "plain answer", "RAG off must delegate to the plain service");
var noEvidence = new AgentAnswerService(inner, (p, ct) => Task.FromResult("I could not find that in the course materials."), trace);
var none = await noEvidence.AnswerAsync("Final exam date?", true, Array.Empty<CourseChunk>());
Assert(!none.HasSufficientEvidence && none.Citations.Count == 0, "no tool evidence means no citations and no grounded flag");
var failing = new AgentAnswerService(inner, (p, ct) => throw new HttpRequestException("down"), trace);
var failed = await failing.AnswerAsync("anything", true, Array.Empty<CourseChunk>());
Assert(!failed.HasSufficientEvidence && failed.Answer.Contains("could not complete"), "agent failure is reported, not thrown");
Console.WriteLine("PASS: AgentAnswerService cites only retrieved rows, bypasses the agent when RAG is off, and survives agent failures");

Console.WriteLine("All agent tool tests passed.");

sealed class FakeSearch : ICourseSearchService
{
    public string? LastCourse { get; private set; }

    public Task<IReadOnlyList<CourseChunk>> SearchAsync(string query, string courseCode, int topK, CancellationToken cancellationToken = default)
    {
        LastCourse = courseCode;
        IReadOnlyList<CourseChunk> chunks = new[]
        {
            new CourseChunk("COMP212", "MVVM", "Lecture", 6, "The ViewModel exposes state and commands.", 0.81, "COMP212-W06-MVVM-001", "Week#6(MVVM).pdf"),
            new CourseChunk("COMP212", "MVVM", "Lecture", 6, "The Model holds data and business rules.", 0.74, "COMP212-W06-MVVM-002", "Week#6(MVVM).pdf")
        };
        return Task.FromResult(chunks);
    }
}

sealed class FakeInner : IAnswerService
{
    public bool Called { get; private set; }

    public Task<AnswerResult> AnswerAsync(string question, bool useRag, IReadOnlyList<CourseChunk> evidence,
        IReadOnlyList<AcademicAssistant.Core.Models.ChatMessage>? conversationHistory = null, CancellationToken cancellationToken = default)
    {
        Called = true;
        return Task.FromResult(new AnswerResult("plain answer", Array.Empty<SourceCitation>(), false));
    }
}
