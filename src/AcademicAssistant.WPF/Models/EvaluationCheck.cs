namespace AcademicAssistant.WPF.Models;

public sealed record EvaluationCheck(string Name, string Detail, bool IsPassed)
{
    public string Status => IsPassed ? "PASS" : "FAIL";
}
