namespace RunbookQA.Core.Answering;

/// <param name="Source">For a retrieved chunk "{docId}#{section}"; for a whole document just the doc id.</param>
public sealed record Citation(string DocId, string Source, string CitedText);

public sealed record Answer(
    string Strategy,
    string Text,
    IReadOnlyList<Citation> Citations,
    IReadOnlyList<string> ContextSources,
    TokenUsage Usage,
    string StopReason,
    TimeSpan Elapsed)
{
    public IReadOnlyList<string> CitedDocIds => Citations.Select(c => c.DocId).Distinct().ToList();
}

public sealed record AnswerOptions(string Model = "claude-opus-5-5", string Effort = "medium", int RetrievalTopK = 5);

public interface IAnswerStrategy
{
    string Name { get; }
    Task<Answer> AnswerAsync(string question, CancellationToken ct);
}
