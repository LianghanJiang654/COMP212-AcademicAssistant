using System.Diagnostics;
using AcademicAssistant.Core.Models;
using AcademicAssistant.Core.Services;

namespace AcademicAssistant.Agent;

/// <summary>
/// An <see cref="IAnswerService"/> for the Agent Chat page. With RAG on, the question goes to the agent, which
/// decides which tools to call; the citations come from the course chunks the search tool really returned.
/// With RAG off it falls back to the plain answer service so the with/without comparison still works.
/// </summary>
public sealed class AgentAnswerService(
    IAnswerService inner,
    Func<string, CancellationToken, Task<string>> runAgent,
    ToolTrace trace) : IAnswerService
{
    private const int MaxHistoryMessages = 6;

    public async Task<AnswerResult> AnswerAsync(
        string question,
        bool useRag,
        IReadOnlyList<CourseChunk> evidence,
        IReadOnlyList<ChatMessage>? conversationHistory = null,
        CancellationToken cancellationToken = default)
    {
        if (!useRag)
            return await inner.AnswerAsync(question, useRag, evidence, conversationHistory, cancellationToken);

        trace.Clear();
        try
        {
            var prompt = BuildPrompt(question, conversationHistory);
            var answer = await runAgent(prompt, cancellationToken);

            var logPath = Path.Combine(AppContext.BaseDirectory, "agent-tool-trace.log");

            if (trace.Calls.Count == 0)
            {
                File.AppendAllText(logPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] No C# tools were invoked.{Environment.NewLine}");
            }
            else
            {
                foreach (var call in trace.Calls)
                {
                    File.AppendAllText(logPath,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] " +
                        $"[Agent Tool] {call.Tool} | " +
                        $"Success: {call.Succeeded} | " +
                        $"Arguments: {call.Arguments} | " +
                        $"Result: {call.Summary}{Environment.NewLine}");
                }
            }
            if (string.IsNullOrWhiteSpace(answer))
                return new AnswerResult("The agent returned no answer. Please try again.", Array.Empty<SourceCitation>(), false);

            var citations = trace.Evidence
                .Select(c => new SourceCitation(c.RecordId, c.CourseCode, c.SourceTitle, c.WeekNumber, c.Source))
                .Where(c => c.IsTraceable)
                .ToArray();
            var usedNonSearchTool = trace.Calls.Any(c => c.Succeeded && c.Tool != "SearchCourseMaterials");
            return new AnswerResult(answer, citations, citations.Length > 0 || usedNonSearchTool);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new AnswerResult($"The agent could not complete the request ({exception.GetType().Name}). Check that Ollama is running and the chat model supports tool calling.",
                Array.Empty<SourceCitation>(), false);
        }
    }

    private static string BuildPrompt(string question, IReadOnlyList<ChatMessage>? history)
    {
        if (history is null || history.Count == 0)
            return question;

        var lines = history
            .TakeLast(MaxHistoryMessages)
            .Select(m => $"{(m.IsUser ? "Student" : "Assistant")}: {m.Content}");
        return $"Conversation so far:\n{string.Join("\n", lines)}\n\nNew question from the student: {question}";
    }
}
