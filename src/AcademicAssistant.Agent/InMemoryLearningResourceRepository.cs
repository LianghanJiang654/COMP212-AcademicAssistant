using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;

namespace AcademicAssistant.Agent;

/// <summary>
/// Small approved list of official learning links for the FindLearningResources tool.
/// Implements the Core repository interface; replace with a SQL-backed repository later if the group wants one.
/// </summary>
public sealed class InMemoryLearningResourceRepository : ILearningResourceRepository
{
    private readonly IReadOnlyList<LearningResource> _resources;

    public InMemoryLearningResourceRepository(IEnumerable<LearningResource>? resources = null)
        => _resources = (resources ?? DefaultResources()).ToList();

    public Task<IReadOnlyList<LearningResource>> SearchAsync(
        string topic,
        string difficultyLevel,
        int topK = 5,
        CancellationToken cancellationToken = default)
    {
        var term = topic.Trim();
        var all = difficultyLevel.Equals("All", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<LearningResource> matches = _resources
            .Where(r => (all || r.DifficultyLevel.Equals(difficultyLevel.Trim(), StringComparison.OrdinalIgnoreCase))
                        && (r.Topic.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || r.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || r.Summary.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .Take(topK)
            .ToList();
        return Task.FromResult(matches);
    }

    private static IEnumerable<LearningResource> DefaultResources()
    {
        yield return new(1, "LINQ documentation", "LINQ", "Beginner", "https://learn.microsoft.com/dotnet/csharp/linq/", "Official documentation for LINQ in C#.", "COMP212");
        yield return new(2, "Asynchronous programming with async and await", "Async", "Intermediate", "https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/", "Official guide to asynchronous C# programming.", "COMP212");
        yield return new(3, "Windows Presentation Foundation overview", "WPF", "Beginner", "https://learn.microsoft.com/dotnet/desktop/wpf/", "Official WPF documentation: XAML, controls and data binding.", "COMP212");
        yield return new(4, "MVVM Toolkit", "MVVM", "Intermediate", "https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/", "Official CommunityToolkit.Mvvm documentation: observable objects, commands and messaging.", "COMP212");
        yield return new(5, "Entity Framework Core", "EF Core Databases", "Intermediate", "https://learn.microsoft.com/ef/core/", "Official EF Core guide to data access with DbContext.", "COMP212");
        yield return new(6, "Machine learning in .NET (ML.NET)", "ML.NET Machine Learning", "Beginner", "https://learn.microsoft.com/dotnet/machine-learning/", "Official ML.NET documentation and tutorials.", "COMP212");
    }
}
