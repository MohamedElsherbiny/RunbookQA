using System.Text.Json;
using System.Text.RegularExpressions;
using RunbookQA.Core.Answering;

namespace RunbookQA.Core.Evals;

public sealed record QaCase
{
    public required string Id { get; init; }
    public required string Question { get; init; }

    /// <summary>False for questions the documentation can't answer: the right response is to say so.</summary>
    public bool Answerable { get; init; } = true;

    /// <summary>Document ids the answer must cite (at least one passage from each).</summary>
    public IReadOnlyList<string> ExpectedSources { get; init; } = [];

    /// <summary>Case-insensitive regexes the answer must match.</summary>
    public IReadOnlyList<string> MustMention { get; init; } = [];

    public static IReadOnlyList<QaCase> LoadFile(string path) =>
        JsonSerializer.Deserialize<List<QaCase>>(File.ReadAllText(path), Json.Options)
        ?? throw new InvalidOperationException($"{path} has no cases.");
}

public sealed record QaGrade(IReadOnlyList<string> MissedFacts, IReadOnlyList<string> UncitedSources, bool? Declined)
{
    public bool Passed => MissedFacts.Count == 0 && UncitedSources.Count == 0 && Declined != false;
}

public sealed record QaResult(QaCase Case, string Strategy, Answer? Answer, QaGrade? Grade, string? Error)
{
    public bool Passed => Grade?.Passed == true;
}

/// <summary>
/// Deterministic grading. An answerable question passes when the answer contains
/// every required fact and cites every expected document; citing the right source
/// matters as much as saying the right thing, because engineers will follow the link.
/// An unanswerable question passes when the answer says the docs don't cover it.
/// </summary>
public static class QaGrader
{
    public const string DeclinePattern =
        @"(doesn't|does not|don't|do not|isn't|is not|aren't|are not) (cover|contain|include|mention|say|describe|have|address|list|give|provide|specify)" +
        @"|not (covered|documented|mentioned|described)|no (information|runbook|documentation|mention|guidance)" +
        @"|(couldn't|could not|can't|cannot) find";

    public static QaGrade Grade(QaCase qa, Answer answer)
    {
        var missed = qa.MustMention.Where(p => !Matches(answer.Text, p)).ToList();
        var cited = answer.CitedDocIds.ToHashSet(StringComparer.Ordinal);
        var uncited = qa.ExpectedSources.Where(s => !cited.Contains(s)).ToList();
        bool? declined = qa.Answerable ? null : Matches(answer.Text, DeclinePattern);
        return new QaGrade(missed, uncited, declined);
    }

    private static bool Matches(string text, string pattern) =>
        Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}

public sealed class QaRunner(IReadOnlyList<IAnswerStrategy> strategies, TextWriter progress)
{
    /// <summary>
    /// Runs every question through each strategy in turn. One strategy at a time (not
    /// interleaved) keeps the full-context cache warm: its questions run back to back.
    /// </summary>
    public async Task<IReadOnlyList<QaResult>> RunAsync(IReadOnlyList<QaCase> cases, CancellationToken ct)
    {
        var results = new List<QaResult>();
        foreach (var strategy in strategies)
        {
            for (int i = 0; i < cases.Count; i++)
            {
                var qa = cases[i];
                progress.Write($"[{strategy.Name} {i + 1}/{cases.Count}] {qa.Id} ... ");
                QaResult result;
                try
                {
                    var answer = await strategy.AnswerAsync(qa.Question, ct);
                    result = new QaResult(qa, strategy.Name, answer, QaGrader.Grade(qa, answer), null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    result = new QaResult(qa, strategy.Name, null, null, ex.Message);
                }
                progress.WriteLine(result.Passed ? "PASS" : result.Error is null ? "FAIL" : "ERROR");
                results.Add(result);
            }
        }
        return results;
    }
}

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };
}
