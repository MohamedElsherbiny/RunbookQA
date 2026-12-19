using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic;

namespace RunbookQA.Tests;

/// <summary>
/// A fake Claude API. Each request is recorded and answered with the next scripted
/// response whose path matches, so tests check both what the code sends and how it
/// handles what comes back, without network calls or an API key.
/// </summary>
internal sealed class ScriptedClaude : HttpMessageHandler
{
    private readonly Queue<(string PathContains, string Body)> _responses = new();

    public List<(string Method, string Path, JsonElement? Body)> Requests { get; } = [];

    public ScriptedClaude Respond(string pathContains, string body)
    {
        _responses.Enqueue((pathContains, body));
        return this;
    }

    public AnthropicClient Client() => new()
    {
        HttpClient = new HttpClient(this),
        ApiKey = "test-key",
        BaseUrl = "https://claude.test",
        MaxRetries = 0,
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        JsonElement? body = null;
        if (request.Content is not null)
        {
            var text = await request.Content.ReadAsStringAsync(ct);
            if (text.Length > 0) body = JsonDocument.Parse(text).RootElement.Clone();
        }
        var path = request.RequestUri!.AbsolutePath;
        Requests.Add((request.Method.Method, path, body));

        if (_responses.Count == 0)
            throw new InvalidOperationException($"Unscripted request: {request.Method} {path}");
        var (expected, response) = _responses.Dequeue();
        if (!path.Contains(expected))
            throw new InvalidOperationException($"Expected a request to '{expected}' but got {request.Method} {path}");

        var mediaType = path.EndsWith("/results") ? "application/x-jsonl" : "application/json";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, mediaType) };
    }

    public static string Message(string stopReason, string contentJson, int input = 100, int cacheWrite = 0, int cacheRead = 0) => $$"""
        {
          "id": "msg_test", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": {{contentJson}},
          "stop_reason": "{{stopReason}}", "stop_sequence": null,
          "usage": { "input_tokens": {{input}}, "output_tokens": 50,
                     "cache_creation_input_tokens": {{cacheWrite}}, "cache_read_input_tokens": {{cacheRead}} }
        }
        """;
}
