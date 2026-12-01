using AcademicAssistant.Core.Models;

namespace AcademicAssistant.Core.Services;

public sealed class LearningResourceService(ILearningResourceRepository repository)
{
    private static readonly HashSet<string> AllowedDifficulties =
        new(["Beginner", "Intermediate", "Advanced", "All"], StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<LearningResource>> FindLearningResourcesAsync(
        string topic,
        string difficultyLevel,
        int topK = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(topic))
            throw new ArgumentException("Topic cannot be empty.", nameof(topic));
        if (topic.Trim().Length > 200)
            throw new ArgumentException("Topic cannot exceed 200 characters.", nameof(topic));
        if (string.IsNullOrWhiteSpace(difficultyLevel) || !AllowedDifficulties.Contains(difficultyLevel.Trim()))
            throw new ArgumentException("Difficulty must be Beginner, Intermediate, Advanced, or All.", nameof(difficultyLevel));
        if (topK is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(topK), "topK must be between 1 and 20.");

        var results = await repository.SearchAsync(topic.Trim(), difficultyLevel.Trim(), topK, cancellationToken);
        return results
            .Where(r => !string.IsNullOrWhiteSpace(r.Title) && Uri.TryCreate(r.Url, UriKind.Absolute, out var uri)
                        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            .Take(topK)
            .ToArray();
    }
}
