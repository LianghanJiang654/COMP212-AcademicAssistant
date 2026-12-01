using AcademicAssistant.Core.Models;

namespace AcademicAssistant.Core.Services;

/// <summary>Calculates weighted course grades without making assumptions about ungraded work.</summary>
public sealed class GradeCalculator
{
    private const double Tolerance = 0.000001;

    public GradeCalculationResult CalculateGrade(
        IReadOnlyCollection<AssessmentItem> completedWork,
        double remainingWeight,
        double targetGrade)
    {
        ArgumentNullException.ThrowIfNull(completedWork);
        ValidatePercentage(remainingWeight, nameof(remainingWeight));
        ValidatePercentage(targetGrade, nameof(targetGrade));

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        double completedWeight = 0;
        double weightedPoints = 0;

        foreach (var item in completedWork)
        {
            if (item is null)
                throw new ArgumentException("Completed work cannot contain a null assessment.", nameof(completedWork));
            if (string.IsNullOrWhiteSpace(item.Name))
                throw new ArgumentException("Every assessment must have a name.", nameof(completedWork));
            if (!names.Add(item.Name.Trim()))
                throw new ArgumentException($"Duplicate assessment name: {item.Name}.", nameof(completedWork));

            ValidatePercentage(item.Score, $"{item.Name}.Score");
            ValidatePercentage(item.Weight, $"{item.Name}.Weight");
            if (item.Weight <= 0)
                throw new ArgumentOutOfRangeException(nameof(completedWork), $"Assessment '{item.Name}' must have a weight greater than zero.");

            completedWeight += item.Weight;
            weightedPoints += item.Score * item.Weight / 100.0;
        }

        if (completedWeight > 100 + Tolerance)
            throw new ArgumentException("The total completed assessment weight cannot exceed 100%.", nameof(completedWork));
        if (Math.Abs(completedWeight + remainingWeight - 100) > 0.01)
            throw new ArgumentException(
                $"Completed weights ({completedWeight:F2}%) plus remaining weight ({remainingWeight:F2}%) must equal 100%.",
                nameof(remainingWeight));

        var currentAverage = completedWeight > Tolerance ? weightedPoints / (completedWeight / 100.0) : 0;
        double? requiredScore;
        bool achievable;
        string explanation;

        if (remainingWeight <= Tolerance)
        {
            // No coursework remains, so a required remaining score is undefined (N/A), not 0%.
            requiredScore = null;
            achievable = weightedPoints + Tolerance >= targetGrade;
            explanation = achievable
                ? $"No course weight remains. The target has already been achieved; the final course grade is fixed at {weightedPoints:F2}%."
                : $"No course weight remains. The target of {targetGrade:F2}% cannot be reached; the final course grade is fixed at {weightedPoints:F2}%.";
        }
        else
        {
            var calculatedRequiredScore = (targetGrade - weightedPoints) / (remainingWeight / 100.0);
            achievable = calculatedRequiredScore <= 100 + Tolerance;
            if (calculatedRequiredScore <= 0)
            {
                requiredScore = 0;
                explanation = "The target has already been secured; a 0% on the remaining work would still meet it.";
            }
            else if (achievable)
            {
                requiredScore = calculatedRequiredScore;
                explanation = $"You need at least {calculatedRequiredScore:F2}% across the remaining {remainingWeight:F2}% of coursework to finish with {targetGrade:F2}%.";
            }
            else
            {
                requiredScore = calculatedRequiredScore;
                explanation = $"The target is not mathematically achievable. You would need {calculatedRequiredScore:F2}% on the remaining work, above the maximum of 100%.";
            }
        }

        return new GradeCalculationResult(
            Math.Round(completedWeight, 2),
            Math.Round(remainingWeight, 2),
            Math.Round(currentAverage, 2),
            Math.Round(weightedPoints, 2),
            requiredScore.HasValue ? Math.Round(requiredScore.Value, 2) : null,
            achievable,
            explanation);
    }

    private static void ValidatePercentage(double value, string parameterName)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value > 100)
            throw new ArgumentOutOfRangeException(parameterName, value, "Value must be a finite percentage between 0 and 100.");
    }
}
