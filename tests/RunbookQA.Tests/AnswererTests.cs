using RunbookQA.Core.Answering;

namespace RunbookQA.Tests;

public class RetrievalAnswererTests
{
    private const string CitedAnswer = """
        [
          { "type": "text", "text": "Never flush database 0; it holds sessions.",
            "citations": [ { "type": "search_result_location", "source": "rb-redis-cache#overview", "title": "Redis",
                             "cited_text": "Flushing logs every customer out", "search_result_index": 0,
                             "start_block_index": 0, "end_block_index": 1 } ] },
          { "type": "text", "text": " Flush database 2 with -n 2 instead." }
        ]
        """;

    [Fact]
    public async Task Sends_top_chunks_as_citable_search_results_before_the_question()
    {
        var fake = new ScriptedClaude().Respond("/v1/messages", ScriptedClaude.Message("end_turn", CitedAnswer));
        var answerer = new RetrievalAnswerer(fake.Client(), TestData.Index, new AnswerOptions(RetrievalTopK: 3));

        var answer = await answerer.AnswerAsync("Can I flush redis database 0?", CancellationToken.None);

        var content = fake.Requests.Single().Body!.Value.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal(4, content.GetArrayLength()); // 3 search results + the question
        var first = content[0];
        Assert.Equal("search_result", first.GetProperty("type").GetString());
        Assert.Contains("redis", first.GetProperty("source").GetString());
        Assert.True(first.GetProperty("citations").GetProperty("enabled").GetBoolean());
        Assert.Equal("Can I flush redis database 0?", content[3].GetProperty("text").GetString());
        Assert.Equal(3, answer.ContextSources.Count);
    }

    [Fact]
    public async Task Maps_citations_to_documents_and_numbers_them_in_the_text()
    {
        var fake = new ScriptedClaude().Respond("/v1/messages", ScriptedClaude.Message("end_turn", CitedAnswer));
        var answerer = new RetrievalAnswerer(fake.Client(), TestData.Index, new AnswerOptions());

        var answer = await answerer.AnswerAsync("flush redis", CancellationToken.None);

        Assert.Equal(["rb-redis-cache"], answer.CitedDocIds);
        Assert.StartsWith("Never flush database 0; it holds sessions. [1] Flush database 2", answer.Text);
        Assert.EndsWith("[1] rb-redis-cache#overview", answer.Text);
    }

    [Fact]
    public async Task Sends_model_effort_and_refusal_fallback()
    {
        var fake = new ScriptedClaude().Respond("/v1/messages", ScriptedClaude.Message("end_turn", """[{"type":"text","text":"ok"}]"""));
        await new RetrievalAnswerer(fake.Client(), TestData.Index, new AnswerOptions(Effort: "low")).AnswerAsync("q", CancellationToken.None);

        var body = fake.Requests.Single().Body!.Value;
        Assert.Equal("claude-opus-5-5", body.GetProperty("model").GetString());
        Assert.Equal("low", body.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("default", body.GetProperty("fallbacks").GetString());
    }

    [Fact]
    public async Task Refusal_gives_a_clear_message()
    {
        var fake = new ScriptedClaude().Respond("/v1/messages", ScriptedClaude.Message("refusal", "[]"));
        var answer = await new RetrievalAnswerer(fake.Client(), TestData.Index, new AnswerOptions()).AnswerAsync("q", CancellationToken.None);
        Assert.Contains("declined", answer.Text);
        Assert.Empty(answer.Citations);
    }
}

public class FullContextAnswererTests
{
    [Fact]
    public async Task Sends_every_document_with_one_cache_breakpoint_after_the_last()
    {
        var fake = new ScriptedClaude().Respond("/v1/messages", ScriptedClaude.Message("end_turn", """[{"type":"text","text":"ok"}]"""));
        await new FullContextAnswerer(fake.Client(), TestData.Documents, new AnswerOptions()).AnswerAsync("q", CancellationToken.None);

        var content = fake.Requests.Single().Body!.Value.GetProperty("messages")[0].GetProperty("content").EnumerateArray().ToList();
        var documents = content.Where(b => b.GetProperty("type").GetString() == "document").ToList();

        Assert.Equal(TestData.Documents.Count, documents.Count);
        Assert.Equal(1, documents.Count(d => d.TryGetProperty("cache_control", out var cc) && cc.ValueKind != System.Text.Json.JsonValueKind.Null));
        Assert.True(documents[^1].TryGetProperty("cache_control", out _));
        Assert.Equal("text", content[^1].GetProperty("type").GetString()); // the question comes after the cached prefix
    }

    [Fact]
    public async Task Maps_document_index_citations_and_reads_cache_usage()
    {
        var targetIndex = TestData.Documents.ToList().FindIndex(d => d.Id == "rb-rollback");
        var response = ScriptedClaude.Message("end_turn", $$"""
            [ { "type": "text", "text": "About 3 minutes.",
                "citations": [ { "type": "char_location", "document_index": {{targetIndex}}, "document_title": "Rolling back",
                                 "cited_text": "A swap takes about 3 minutes", "start_char_index": 0, "end_char_index": 10 } ] } ]
            """, input: 20, cacheWrite: 0, cacheRead: 9000);
        var fake = new ScriptedClaude().Respond("/v1/messages", response);

        var answer = await new FullContextAnswerer(fake.Client(), TestData.Documents, new AnswerOptions()).AnswerAsync("q", CancellationToken.None);

        Assert.Equal(["rb-rollback"], answer.CitedDocIds);
        Assert.Equal(9000, answer.Usage.CacheRead);
        Assert.Equal(9020, answer.Usage.TotalInput);
    }
}
