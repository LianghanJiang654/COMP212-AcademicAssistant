namespace AcademicAssistant.Core.Models;

public sealed record ChatMessage(
    string Role,
    string Content,
    DateTime Timestamp,
    bool UsesRetrievedEvidence = false)
{
    public bool IsUser => Role.Equals("You", StringComparison.OrdinalIgnoreCase) ||
                          Role.Equals("User", StringComparison.OrdinalIgnoreCase);
    public string TimeLabel => Timestamp.ToString("h:mm tt");
}
