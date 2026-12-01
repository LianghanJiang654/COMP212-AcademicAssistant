using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static AssessmentItem Item(string name, double score, double weight) =>
    new() { Name = name, Score = score, Weight = weight };

var calculator = new GradeCalculator();
var baseline = new[]
{
    Item("Midterm", 82, 30),
    Item("Assignments", 90, 20)
};

var normal = calculator.CalculateGrade(baseline, remainingWeight: 50, targetGrade: 85);
Assert(normal.RequiredRemainingScore.HasValue && Math.Abs(normal.RequiredRemainingScore.Value - 84.8) < 0.001,
    $"Expected 84.80 but got {normal.RequiredRemainingScore?.ToString("F2") ?? "N/A"}.");
Assert(normal.IsTargetAchievable, "The 85% target should be achievable in the baseline scenario.");
Console.WriteLine("PASS: weighted grade calculation (expected 84.80%)");

var impossible = calculator.CalculateGrade(
    [Item("Midterm", 0, 30), Item("Assignments", 100, 20)],
    remainingWeight: 50,
    targetGrade: 85);
Assert(impossible.RequiredRemainingScore.HasValue && Math.Abs(impossible.RequiredRemainingScore.Value - 130) < 0.001,
    "An impossible target should report the required 130% score.");
Assert(!impossible.IsTargetAchievable, "A 130% required score must be marked impossible.");
Console.WriteLine("PASS: mathematically impossible target (130.00%)");

var noRemainingUnachievable = calculator.CalculateGrade(
    [Item("Midterm", 0, 30), Item("Assignments", 100, 70)],
    remainingWeight: 0,
    targetGrade: 100);
Assert(noRemainingUnachievable.RequiredRemainingScore is null,
    "No remaining coursework must report N/A, not a misleading 0% required score.");
Assert(!noRemainingUnachievable.IsTargetAchievable, "A fixed 70% final grade cannot reach a 100% target.");
Assert(Math.Abs(noRemainingUnachievable.CurrentCourseContribution - 70) < 0.001,
    "The fixed final course contribution should be 70%.");
Console.WriteLine("PASS: zero remaining weight (N/A, fixed final grade 70.00%)");

var noRemainingAchieved = calculator.CalculateGrade(
    [Item("Midterm", 100, 30), Item("Assignments", 100, 70)],
    remainingWeight: 0,
    targetGrade: 100);
Assert(noRemainingAchieved.RequiredRemainingScore is null && noRemainingAchieved.IsTargetAchievable,
    "A target already achieved with no work remaining must report N/A and achieved.");
Console.WriteLine("PASS: zero remaining weight with target already achieved");

var decimalScore = calculator.CalculateGrade(
    [Item("Midterm", 82.5, 60), Item("Assignments", 90, 40)],
    remainingWeight: 0,
    targetGrade: 85);
Assert(decimalScore.RequiredRemainingScore is null && Math.Abs(decimalScore.CurrentCourseContribution - 85.5) < 0.001,
    "Decimal scores should be accepted and calculated to two decimal places.");
Console.WriteLine("PASS: decimal score and zero-remaining-work case");

var alreadySecured = calculator.CalculateGrade(baseline, remainingWeight: 50, targetGrade: 40);
Assert(alreadySecured.RequiredRemainingScore.HasValue && alreadySecured.RequiredRemainingScore.Value == 0,
    "An already-secured target should require 0% on remaining work.");
Console.WriteLine("PASS: target already secured before remaining coursework");

AssertThrows<ArgumentException>(() => calculator.CalculateGrade(baseline, remainingWeight: 40, targetGrade: 85),
    "Weights totaling 90% must be rejected.");
AssertThrows<ArgumentOutOfRangeException>(() => calculator.CalculateGrade(
    [Item("Midterm", 101, 30), Item("Assignments", 90, 20)], 50, 85),
    "Scores above 100% must be rejected.");
AssertThrows<ArgumentOutOfRangeException>(() => calculator.CalculateGrade(
    [Item("Midterm", -1, 30), Item("Assignments", 90, 20)], 50, 85),
    "Negative scores must be rejected.");
Console.WriteLine("PASS: weight validation and score range validation");

static void AssertThrows<TException>(Action action, string message) where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }
    throw new InvalidOperationException(message);
}
