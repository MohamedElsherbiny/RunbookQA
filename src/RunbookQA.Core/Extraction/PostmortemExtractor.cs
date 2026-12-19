using Anthropic;
using Anthropic.Helpers;
using Anthropic.Models.Messages;
using Anthropic.Models.Messages.Batches;
using Anthropic.Services;
using RunbookQA.Core.Corpus;

namespace RunbookQA.Core.Extraction;

/// <summary>
/// Pulls structured facts out of postmortems, in one of two ways:
///
///  - <see cref="ExtractAsync"/>: one request per document, results straight away.
///  - <see cref="ExtractBatchAsync"/>: all documents in one Message Batch. Half the
///    price, but asynchronous: results usually arrive within minutes, and the API
///    allows up to 24 hours. Right for back-filling hundreds of old postmortems.
///
/// Both send the same request, so their results can be compared directly.
/// </summary>
public sealed class PostmortemExtractor(AnthropicClient client, string model = "claude-opus-5-5", string effort = "medium")
{
    internal const string SystemPrompt = """
        You extract facts from incident postmortems. Use only what the postmortem says.

        Field definitions:
        - severity: as stated in the postmortem.
        - servicesAffected: the service names the postmortem says were affected, e.g. "checkout-api".
        - rootCauseCategory, by what triggered the incident:
            deployment: a release of our own code.
            configuration: a wrong or expired setting, certificate, DNS record or other infrastructure configuration.
            capacity: more load than the system was scaled for.
            dependency: a failure in a third-party or upstream system.
            operational: a manual action by an engineer during operations.
            data: wrong or duplicated data produced by a job or process, with no code change.
        - detectedBy: alert if an automated alert or monitor first raised it, customer_report if customers or
          support did, manual if an engineer noticed it without an alert.
        - minutesToDetect: minutes from the start of the incident to the first detection.
        - minutesToResolve: minutes from the start of the incident to the end of customer impact. Ignore
          later events such as clean-up or switching back.
          Count across days where the timeline spans midnight.
        - customerImpact: one sentence.
        - actionItems: each action item, briefly.
        """;

    public async Task<ExtractionResult> ExtractAsync(CorpusDocument doc, CancellationToken ct)
    {
        try
        {
            // Create<T> derives the JSON schema from PostmortemFacts and parses the reply into it.
            var response = await client.Messages.Create<PostmortemFacts>(new MessageCreateParams
            {
                Model = model,
                MaxTokens = 4096,
                System = SystemPrompt,
                OutputConfig = new OutputConfig { Effort = ParseEffort(effort) },
                Messages = [new UserMessageParam { Content = Prompt(doc) }],
            }, ct);

            var usage = Usage(response.Usage);
            if (response.StopReason?.Raw() != "end_turn")
                return new ExtractionResult(doc.Id, null, $"stopped with {response.StopReason?.Raw()}", usage);

            var facts = response.Content.Select(b => b.Parsed()).OfType<PostmortemFacts>().FirstOrDefault();
            return new ExtractionResult(doc.Id, facts, facts is null ? "no parsable output" : null, usage);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ExtractionResult(doc.Id, null, ex.Message, TokenUsage.Zero);
        }
    }

    public async Task<IReadOnlyList<ExtractionResult>> ExtractBatchAsync(
        IReadOnlyList<CorpusDocument> docs, TimeSpan pollInterval, TextWriter progress, CancellationToken ct)
    {
        // A batch request can't use Create<T>, so build the same JSON-schema format by hand.
        var format = StructuredOutput.CreateJsonFormat<PostmortemFacts>();

        var batch = await client.Messages.Batches.Create(new BatchCreateParams
        {
            Requests = docs.Select(doc => new Request
            {
                CustomID = doc.Id, // results come back in any order: match them by this id
                Params = new()
                {
                    Model = model,
                    MaxTokens = 4096,
                    System = SystemPrompt,
                    OutputConfig = new OutputConfig { Effort = ParseEffort(effort), Format = format },
                    Messages = [new UserMessageParam { Content = Prompt(doc) }],
                },
            }).ToList(),
        }, ct);

        progress.WriteLine($"Batch {batch.ID} created with {docs.Count} requests.");
        while (batch.ProcessingStatus.Raw() != "ended")
        {
            await Task.Delay(pollInterval, ct);
            batch = await client.Messages.Batches.Retrieve(batch.ID, cancellationToken: ct);
            progress.WriteLine($"  {batch.ProcessingStatus.Raw()}: {batch.RequestCounts.Succeeded} succeeded, {batch.RequestCounts.Processing} processing");
        }

        var results = new Dictionary<string, ExtractionResult>();
        await foreach (var item in client.Messages.Batches.ResultsStreaming(batch.ID, cancellationToken: ct))
        {
            if (item.Result.TryPickSucceeded(out var ok))
            {
                var text = string.Concat(ok.Message.Content.Select(b => b.TryPickText(out TextBlock? t) ? t.Text : ""));
                PostmortemFacts? facts = null;
                string? error = null;
                try
                {
                    facts = StructuredOutput.Parse<PostmortemFacts>(text);
                }
                catch (Exception ex)
                {
                    error = $"could not parse output: {ex.Message}";
                }
                results[item.CustomID] = new ExtractionResult(item.CustomID, facts, error, Usage(ok.Message.Usage));
            }
            else
            {
                var reason = item.Result.TryPickErrored(out var failed) ? failed.Error.Error.Type.Raw()
                    : item.Result.TryPickExpired(out _) ? "expired"
                    : "canceled";
                results[item.CustomID] = new ExtractionResult(item.CustomID, null, reason, TokenUsage.Zero);
            }
        }

        return docs.Select(d => results.GetValueOrDefault(d.Id) ?? new ExtractionResult(d.Id, null, "missing from batch results", TokenUsage.Zero)).ToList();
    }

    private static string Prompt(CorpusDocument doc) => $"Extract the facts from this postmortem.\n\n<postmortem>\n{doc.Body}\n</postmortem>";

    private static TokenUsage Usage(Usage u) =>
        new(u.InputTokens, u.CacheCreationInputTokens ?? 0, u.CacheReadInputTokens ?? 0, u.OutputTokens);

    private static Effort ParseEffort(string value) => value.ToLowerInvariant() switch
    {
        "low" => Effort.Low,
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "max" => Effort.Max,
        _ => throw new ArgumentException($"Unknown effort '{value}'. Use low, medium, high or max."),
    };
}
