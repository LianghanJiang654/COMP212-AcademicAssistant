using AcademicAssistant.Agent;
using AcademicAssistant.Core.Services;
using AcademicAssistant.Infrastructure.Configuration;
using AcademicAssistant.Infrastructure.Embeddings;
using AcademicAssistant.Infrastructure.Search;

namespace AcademicAssistant.IngestionTool;

/// <summary>
/// --agent "prompt"
/// Runs one prompt through the Microsoft Agent Framework agent against the real SQL Server vector search and
/// prints every tool the agent called (with arguments and results) before its final answer. Use it to capture
/// evidence of multi-step tool use for the report.
/// </summary>
internal static class AgentCommand
{
    public static async Task<int> RunAsync(string[] args, AssistantIntegrationOptions options, IEmbeddingService embeddingService)
    {
        if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException("Usage: --agent \"your request\"");
        if (!options.Chat.Provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The agent command currently supports Chat:Provider = Ollama (a model with tool calling, such as qwen2.5:7b).");

        var trace = new ToolTrace();
        var tools = new AcademicAgentTools(
            new SqlServerVectorSearchService(options, embeddingService),
            new GradeCalculator(),
            new LearningResourceService(new InMemoryLearningResourceRepository()),
            trace);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(options.Chat.TimeoutSeconds) };
        using var chat = new OllamaChatClient(new OllamaOptions { BaseUrl = options.Chat.BaseUrl, ChatModel = options.Chat.Model }, http);
        var agent = AcademicAgentFactory.Create(chat, tools);

        Console.WriteLine($"Agent model: {options.Chat.Model}   Prompt: {args[1]}");
        var answer = await AcademicAgentFactory.RunAsync(agent, args[1]);

        Console.WriteLine();
        Console.WriteLine($"Tool calls ({trace.Calls.Count}):");
        foreach (var (call, index) in trace.Calls.Select((c, i) => (c, i + 1)))
            Console.WriteLine($"  {index}. {call.Tool}({call.Arguments}) -> {(call.Succeeded ? "ok" : "ERROR")}: {call.Summary}");
        if (trace.Calls.Count == 0)
            Console.WriteLine("  (none - the model answered without calling a tool)");

        Console.WriteLine();
        Console.WriteLine("Answer:");
        Console.WriteLine(answer);
        return 0;
    }
}
