using AcademicAssistant.Core.Models;

namespace AcademicAssistant.Agent;

public sealed record ToolError(string Code, string Message);

/// <summary>Uniform result for every agent tool: either a value or a structured error the model can report.</summary>
public sealed record ToolResult<T>
{
    public bool Succeeded { get; init; }
    public T? Value { get; init; }
    public ToolError? Error { get; init; }

    public static ToolResult<T> Ok(T value) => new() { Succeeded = true, Value = value };

    public static ToolResult<T> Fail(string code, string message) =>
        new() { Succeeded = false, Error = new ToolError(code, message) };
}

/// <summary>Tool input shape for completed work. Mapped onto the Core <see cref="AssessmentItem"/>.</summary>
public sealed record GradeItem(string Name, double EarnedPercent, double WeightPercent);

/// <summary>A course chunk as the agent sees it (the evidence text plus its source metadata, never a vector).</summary>
public sealed record SearchHit(
    string RecordId,
    string CourseCode,
    string SourceTitle,
    string Category,
    int WeekNumber,
    double Similarity,
    string Content,
    string Source);

public sealed record ToolCallRecord(string Tool, string Arguments, bool Succeeded, string Summary);

/// <summary>
/// Records what the agent actually did during one run (tool calls) and which course chunks it retrieved,
/// so the UI can show real tool activity and build citations from database rows, not from model text.
/// </summary>
public sealed class ToolTrace
{
    private readonly object _gate = new();
    private readonly List<ToolCallRecord> _calls = new();
    private readonly Dictionary<string, CourseChunk> _evidence = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ToolCallRecord> Calls { get { lock (_gate) return _calls.ToArray(); } }
    public IReadOnlyList<CourseChunk> Evidence { get { lock (_gate) return _evidence.Values.ToArray(); } }

    public void AddCall(ToolCallRecord call) { lock (_gate) _calls.Add(call); }

    public void AddEvidence(IEnumerable<CourseChunk> chunks)
    {
        lock (_gate)
        {
            foreach (var chunk in chunks)
            {
                var key = string.IsNullOrWhiteSpace(chunk.RecordId) ? $"{chunk.CourseCode}|{chunk.SourceTitle}|{chunk.WeekNumber}" : chunk.RecordId;
                _evidence.TryAdd(key, chunk);
            }
        }
    }

    public void Clear()
    {
        lock (_gate) { _calls.Clear(); _evidence.Clear(); }
    }
}
