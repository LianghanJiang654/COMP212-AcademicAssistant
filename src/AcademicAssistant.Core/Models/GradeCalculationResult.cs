namespace AcademicAssistant.Core.Models;

public sealed record GradeCalculationResult(
    double CompletedWeight,
    double RemainingWeight,
    double CurrentWeightedAverage,
    double CurrentCourseContribution,
    double? RequiredRemainingScore,
    bool IsTargetAchievable,
    string Explanation);
