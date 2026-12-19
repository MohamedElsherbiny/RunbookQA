using System.Text.Json;
using Anthropic.Helpers;
using RunbookQA.Core.Evals;
using RunbookQA.Core.Extraction;

namespace RunbookQA.Tests;

public class ExtractionTests
{
    private const string FactsJson = """
        {"severity":"sev1","servicesAffected":["checkout-api"],"rootCauseCategory":"deployment","rootCauseSummary":"bug",
         "detectedBy":"alert","minutesToDetect":4,"minutesToResolve":23,"customerImpact":"7% failed","actionItems":["flag it"]}
        """;

    private static string TextReply(string json) =>
        ScriptedClaude.Message("end_turn", $$"""[{ "type": "text", "text": {{JsonSerializer.Serialize(json)}} }]""");

    [Fact]
    public void Schema_lists_enum_values_as_strings()
    {
        var schema = JsonSerializer.Serialize(StructuredOutput.CreateJsonFormat<PostmortemFacts>());

        // The SDK names enum values in snake_case; the prompt uses the same names.
        Assert.Contains("\"sev1\"", schema);
        Assert.Contains("\"customer_report\"", schema);
        Assert.Contains("minutesToResolve", schema, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sync_extraction_requests_a_json_schema_and_parses_the_reply()
    {
        var fake = new ScriptedClaude().Respond("/v1/messages", TextReply(FactsJson));
        var doc = TestData.Documents.First(d => d.Type == "postmortem");

        var result = await new PostmortemExtractor(fake.Client()).ExtractAsync(doc, CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(Severity.SEV1, result.Facts!.Severity);
        Assert.Equal(23, result.Facts.MinutesToResolve);
        var format = fake.Requests.Single().Body!.Value.GetProperty("output_config").GetProperty("format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Batch_extraction_matches_results_by_custom_id_whatever_their_order()
    {
        var docs = TestData.Documents.Where(d => d.Type == "postmortem").Take(2).ToList();
        const string ended = """
            { "id": "msgbatch_1", "type": "message_batch", "processing_status": "ended",
              "request_counts": { "processing": 0, "succeeded": 1, "errored": 1, "canceled": 0, "expired": 0 },
              "created_at": "2026-12-19T10:00:00Z", "expires_at": "2026-12-20T10:00:00Z", "ended_at": "2026-12-19T10:02:00Z",
              "cancel_initiated_at": null, "archived_at": null,
              "results_url": "https://claude.test/v1/messages/batches/msgbatch_1/results" }
            """;
        var message = JsonSerializer.Deserialize<JsonElement>(TextReply(FactsJson));
        // Results deliberately in the opposite order to the requests.
        var results = string.Join("\n",
            JsonSerializer.Serialize(new { custom_id = docs[1].Id, result = new { type = "errored", error = new { type = "error", error = new { type = "overloaded_error", message = "busy" } } } }),
            JsonSerializer.Serialize(new { custom_id = docs[0].Id, result = new { type = "succeeded", message } }));

        var fake = new ScriptedClaude()
            .Respond("/v1/messages/batches", ended)
            .Respond("/results", results);

        var extracted = await new PostmortemExtractor(fake.Client())
            .ExtractBatchAsync(docs, TimeSpan.Zero, TextWriter.Null, CancellationToken.None);

        Assert.Equal(docs.Select(d => d.Id), extracted.Select(r => r.DocId));
        Assert.Equal(Severity.SEV1, extracted[0].Facts!.Severity);
        Assert.Equal("overloaded_error", extracted[1].Error);

        var request = fake.Requests[0].Body!.Value.GetProperty("requests");
        Assert.Equal(docs[0].Id, request[0].GetProperty("custom_id").GetString());
        Assert.Equal("json_schema", request[0].GetProperty("params").GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
    }

    [Fact]
    public void Grader_allows_a_minute_of_tolerance_and_any_listed_service()
    {
        var expected = new ExpectedFacts("pm", Severity.SEV2, RootCauseCategory.Operational, DetectionSource.CustomerReport, 6, 40, ["web-frontend", "redis"]);
        var actual = new PostmortemFacts
        {
            Severity = Severity.SEV2,
            RootCauseCategory = RootCauseCategory.Configuration,
            DetectedBy = DetectionSource.CustomerReport,
            MinutesToDetect = 7,
            MinutesToResolve = 45,
            ServicesAffected = ["Redis cache"],
        };

        var checks = ExtractionGrader.Grade(expected, actual).ToDictionary(c => c.Field, c => c.Correct);

        Assert.True(checks["minutesToDetect"]);
        Assert.False(checks["minutesToResolve"]);
        Assert.False(checks["rootCauseCategory"]);
        Assert.True(checks["servicesAffected"]);
    }
}
