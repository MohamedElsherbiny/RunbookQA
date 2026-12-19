using System.Diagnostics;
using System.Text;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace RunbookQA.Core.Answering;

/// <summary>
/// The Claude call shared by both strategies. They differ only in what context they
/// put in front of the question; the request settings, citation handling and usage
/// accounting are the same, so a comparison between them is fair.
/// </summary>
public abstract class ClaudeAnswerer(AnthropicClient client, AnswerOptions options) : IAnswerStrategy
{
    internal const string SystemPrompt = """
        You answer questions from on-call engineers at an online shop, using their runbooks and incident postmortems.

        - Answer only from the documents provided. If they don't answer the question, say that the
          documentation doesn't cover it, and don't fill the gap from general knowledge.
        - Quote commands, flag names, limits and other values exactly as the documents give them.
        - Be brief: the answer first, then numbered steps if the engineer has something to do.
        """;

    public abstract string Name { get; }

    /// <summary>The context blocks to send before the question, and a citation lookup for them.</summary>
    protected abstract ContextBundle BuildContext(string question);

    protected sealed record ContextBundle(
        List<BetaContentBlockParam> Blocks,
        IReadOnlyList<string> Sources,
        Func<long, string>? DocIdForDocumentIndex = null);

    public async Task<Answer> AnswerAsync(string question, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var context = BuildContext(question);
        var content = new List<BetaContentBlockParam>(context.Blocks) { new BetaTextBlockParam { Text = question } };

        BetaMessage response = await client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = options.Model,
            MaxTokens = 4096,
            System = SystemPrompt,
            Messages = [new BetaUserMessageParam { Content = content }],
            OutputConfig = new BetaOutputConfig { Effort = ParseEffort(options.Effort) },
            // If a safety classifier declines the request, the API retries it on a
            // fallback model inside the same call instead of returning a refusal.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
        }, ct);

        var stopReason = response.StopReason?.Raw() ?? "unknown";
        var (text, citations) = stopReason == "refusal"
            ? ("The model declined to answer this request.", new List<Citation>())
            : RenderWithCitations(response, context.DocIdForDocumentIndex);

        var usage = new TokenUsage(
            response.Usage.InputTokens,
            response.Usage.CacheCreationInputTokens ?? 0,
            response.Usage.CacheReadInputTokens ?? 0,
            response.Usage.OutputTokens);

        return new Answer(Name, text, citations, context.Sources, usage, stopReason, stopwatch.Elapsed);
    }

    /// <summary>
    /// With citations on, Claude splits its answer into text blocks, and each block that
    /// relies on a source carries the passages it used. This joins the blocks and adds a
    /// [n] marker after each cited block, numbering each distinct source once.
    /// </summary>
    private static (string Text, List<Citation> Citations) RenderWithCitations(
        BetaMessage response, Func<long, string>? docIdForDocumentIndex)
    {
        var text = new StringBuilder();
        var citations = new List<Citation>();
        var numbers = new Dictionary<string, int>();

        foreach (var block in response.Content)
        {
            if (!block.TryPickText(out BetaTextBlock? textBlock)) continue;
            text.Append(textBlock.Text);

            var markers = new SortedSet<int>();
            foreach (var citation in textBlock.Citations ?? [])
            {
                Citation? parsed = citation.Value switch
                {
                    // Retrieval strategy: search_result blocks, whose source we set to "{docId}#{section}".
                    BetaCitationSearchResultLocation s => new Citation(s.Source.Split('#')[0], s.Source, s.CitedText),
                    // Full-context strategy: plain-text documents, identified by their position in the request.
                    BetaCitationCharLocation c when docIdForDocumentIndex is not null =>
                        new Citation(docIdForDocumentIndex(c.DocumentIndex), docIdForDocumentIndex(c.DocumentIndex), c.CitedText),
                    _ => null,
                };
                if (parsed is null) continue;

                citations.Add(parsed);
                if (!numbers.TryGetValue(parsed.Source, out var n))
                    numbers[parsed.Source] = n = numbers.Count + 1;
                markers.Add(n);
            }
            foreach (var n in markers) text.Append($" [{n}]");
        }

        if (numbers.Count > 0)
        {
            text.Append("\n\nSources:\n");
            foreach (var (source, n) in numbers.OrderBy(kv => kv.Value))
                text.Append($"[{n}] {source}\n");
        }

        return (text.ToString().Trim(), citations);
    }

    private static Effort ParseEffort(string value) => value.ToLowerInvariant() switch
    {
        "low" => Effort.Low,
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "max" => Effort.Max,
        _ => throw new ArgumentException($"Unknown effort '{value}'. Use low, medium, high or max."),
    };
}
