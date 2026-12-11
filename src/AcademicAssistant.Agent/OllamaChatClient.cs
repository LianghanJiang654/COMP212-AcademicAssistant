// Ported from the group's IntelligentStudentAcademicAssistant project (Ollama IChatClient with tool calling).
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace AcademicAssistant.Agent;

public sealed class OllamaOptions
{
    public string BaseUrl { get; init; } = "http://localhost:11434";
    public string ChatModel { get; init; } = "qwen2.5:7b";
}

public sealed class OllamaChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly OllamaOptions _options;

    public OllamaChatClient(OllamaOptions? options = null, HttpClient? httpClient = null)
    {
        _options = options ?? new OllamaOptions();
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _httpClient.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/') + '/');
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var requestMessages = messages.Select(ToOllamaMessage).ToList();
        var tools = options?.Tools?
            .OfType<AIFunctionDeclaration>()
            .Select(tool => new OllamaTool(
                "function",
                new OllamaToolFunction(tool.Name, tool.Description, tool.JsonSchema)))
            .ToList();

        var response = await _httpClient.PostAsJsonAsync(
            "api/chat",
            new OllamaChatRequest(_options.ChatModel, requestMessages, false, tools),
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new OllamaException($"Ollama chat request failed ({(int)response.StatusCode}): {body}");
        }

        var payload = await response.Content.ReadFromJsonAsync<OllamaChatResponse>(cancellationToken)
            ?? throw new OllamaException("Ollama returned an empty chat response.");

        var responseMessage = payload.Message;
        if (responseMessage is null)
            throw new OllamaException("Ollama returned no message.");

        var contents = new List<AIContent>();
        if (!string.IsNullOrWhiteSpace(responseMessage.Content))
            contents.Add(new TextContent(responseMessage.Content));

        foreach (var (toolCall, index) in (responseMessage.ToolCalls ?? []).Select((call, index) => (call, index)))
        {
            var arguments = toolCall.Function.Arguments.ValueKind == JsonValueKind.Object
                ? toolCall.Function.Arguments.EnumerateObject().ToDictionary(
                    property => property.Name,
                    property => ConvertJsonValue(property.Value))
                : new Dictionary<string, object?>();

            contents.Add(new FunctionCallContent(
                toolCall.Id ?? $"ollama_call_{index}",
                toolCall.Function.Name,
                arguments));
        }

        if (contents.Count == 0)
            throw new OllamaException("Ollama returned no message content.");

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var message in response.Messages)
            yield return new ChatResponseUpdate(message.Role, message.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is not null)
            return null;
        if (serviceType.IsInstanceOfType(this))
            return this;
        if (serviceType.IsInstanceOfType(_options))
            return _options;
        return null;
    }

    public void Dispose() => _httpClient.Dispose();

    private static OllamaMessage ToOllamaMessage(ChatMessage message)
    {
        var role = message.Role == ChatRole.System ? "system"
            : message.Role == ChatRole.Assistant ? "assistant"
            : message.Role == ChatRole.Tool ? "tool"
            : "user";
        var toolCalls = message.Contents.OfType<FunctionCallContent>()
            .Select(call => new OllamaToolCall(
                call.CallId,
                new OllamaFunctionCall(call.Name, call.Arguments)))
            .ToList();
        var toolResults = message.Contents.OfType<FunctionResultContent>()
            .Select(result => JsonSerializer.Serialize(result.Result));
        var content = string.Join("\n", new[] { message.Text, string.Join("\n", toolResults) }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

        return new OllamaMessage(role, content, toolCalls.Count == 0 ? null : toolCalls);
    }

    private static object? ConvertJsonValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().ToDictionary(
            property => property.Name,
            property => ConvertJsonValue(property.Value)),
        JsonValueKind.Array => value.EnumerateArray().Select(ConvertJsonValue).ToArray(),
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number when value.TryGetInt64(out var number) => number,
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };
}

public sealed class OllamaException : Exception
{
    public OllamaException(string message) : base(message) { }
}

internal sealed record OllamaChatRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("messages")] IReadOnlyList<OllamaMessage> Messages,
    [property: JsonPropertyName("stream")] bool Stream,
    [property: JsonPropertyName("tools"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<OllamaTool>? Tools);

internal sealed record OllamaMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("tool_calls"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<OllamaToolCall>? ToolCalls = null);

internal sealed record OllamaChatResponse(
    [property: JsonPropertyName("message")] OllamaResponseMessage? Message);

internal sealed record OllamaResponseMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("tool_calls")] IReadOnlyList<OllamaResponseToolCall>? ToolCalls);

internal sealed record OllamaTool(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("function")] OllamaToolFunction Function);

internal sealed record OllamaToolFunction(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("parameters")] object? Parameters);

internal sealed record OllamaToolCall(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("function")] OllamaFunctionCall Function);

internal sealed record OllamaFunctionCall(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("arguments")] object? Arguments);

internal sealed record OllamaResponseToolCall(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("function")] OllamaResponseFunctionCall Function);

internal sealed record OllamaResponseFunctionCall(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("arguments")] JsonElement Arguments);

