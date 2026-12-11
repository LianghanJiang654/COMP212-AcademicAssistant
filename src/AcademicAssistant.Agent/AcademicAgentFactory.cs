using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace AcademicAssistant.Agent;

public static class AcademicAgentFactory
{
    /// <summary>Wraps a tool-calling chat client in a Microsoft Agent Framework agent with the three tools registered.</summary>
    public static AIAgent Create(IChatClient chatClient, AcademicAgentTools tools)
    {
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentNullException.ThrowIfNull(tools);

        return chatClient.AsAIAgent(
            name: "AcademicAssistantAgent",
            description: "Course assistant that searches COMP212 materials, calculates grades and finds learning resources.",
            instructions: AgentSystemInstructions.Text,
            tools: tools.CreateTools());
    }

    /// <summary>Runs one prompt and returns the final text, so callers need no Agent Framework types.</summary>
    public static async Task<string> RunAsync(AIAgent agent, string prompt, CancellationToken cancellationToken = default)
    {
        var response = await agent.RunAsync(prompt).WaitAsync(cancellationToken);
        return response.Messages.LastOrDefault()?.Text?.Trim() ?? string.Empty;
    }
}
