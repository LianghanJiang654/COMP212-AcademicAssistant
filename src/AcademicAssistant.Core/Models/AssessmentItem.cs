namespace AcademicAssistant.Core.Models;

/// <summary>An assessment that has already been graded.</summary>
public sealed record AssessmentItem
{
    public required string Name { get; init; }
    /// <summary>Earned percentage for this assessment, from 0 to 100.</summary>
    public required double Score { get; init; }
    /// <summary>Course contribution of this assessment, from 0 to 100.</summary>
    public required double Weight { get; init; }
}
