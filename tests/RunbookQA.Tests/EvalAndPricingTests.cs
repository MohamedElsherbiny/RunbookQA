using System.Text.RegularExpressions;
using RunbookQA.Core;
using RunbookQA.Core.Answering;
using RunbookQA.Core.Evals;
using RunbookQA.Core.Extraction;

namespace RunbookQA.Tests;

public class QaGraderTests
{
    private static Answer AnswerWith(string text, params string[] citedDocs) => new(
        "retrieval", text, citedDocs.Select(d => new Citation(d, d, "...")).ToList(), [], TokenUsage.Zero, "end_turn", TimeSpan.Zero);

    private static readonly QaCase Answerable = new()
    {
        Id = "a", Question = "q", ExpectedSources = ["rb-rollback"], MustMention = ["3 minutes"],
    };

    [Fact]
    public void Passes_with_facts_and_citations()
    {
        Assert.True(QaGrader.Grade(Answerable, AnswerWith("About 3 minutes.", "rb-rollback")).Passed);
    }

    [Fact]
    public void Right_answer_without_the_citation_fails()
    {
        var grade = QaGrader.Grade(Answerable, AnswerWith("About 3 minutes."));
        Assert.False(grade.Passed);
        Assert.Equal(["rb-rollback"], grade.UncitedSources);
    }

    [Theory]
    [InlineData("The documentation doesn't cover Kafka.", true)]
    [InlineData("I couldn't find anything about Kafka in the runbooks.", true)]
    [InlineData("The runbooks don't list phone numbers; they are kept in PagerDuty.", true)]
    [InlineData("Run kafka-configs --alter to rotate them.", false)]
    public void Unanswerable_questions_must_be_declined(string text, bool passes)
    {
        var qa = new QaCase { Id = "u", Question = "q", Answerable = false };
        Assert.Equal(passes, QaGrader.Grade(qa, AnswerWith(text)).Passed);
    }

    [Fact]
    public void Bundled_questions_are_valid()
    {
        var cases = TestData.Questions();
        var ids = TestData.Documents.Select(d => d.Id).ToHashSet();

        Assert.Equal(15, cases.Count);
        Assert.Equal(cases.Count, cases.Select(c => c.Id).Distinct().Count());
        foreach (var c in cases)
        {
            Assert.All(c.ExpectedSources, s => Assert.Contains(s, ids));
            Assert.All(c.MustMention, p => _ = new Regex(p));
            Assert.Equal(c.Answerable, c.ExpectedSources.Count > 0);
        }
    }
}

public class PricingTests
{
    [Fact]
    public void Prices_each_token_type_separately()
    {
        // 1M of each type on Opus 5.5: $4 input + $5 cache write + $0.20 cache read + $20 output.
        var usage = new TokenUsage(1_000_000, 1_000_000, 1_000_000, 1_000_000);
        Assert.Equal(29.20m, Pricing.Cost(usage, "claude-opus-5-5"));
    }

    [Fact]
    public void Batch_halves_the_price_and_unknown_models_have_none()
    {
        var usage = new TokenUsage(1_000_000, 0, 0, 0);
        Assert.Equal(2.00m, Pricing.Cost(usage, "claude-opus-5-5", batch: true));
        Assert.Null(Pricing.Cost(usage, "some-other-model"));
    }
}

public class ReportTests
{
    [Fact]
    public void Qa_report_compares_strategies_side_by_side()
    {
        var qa = new QaCase { Id = "c1", Question = "q", ExpectedSources = ["rb-rollback"], MustMention = ["3 minutes"] };
        Answer Make(string strategy, long cacheRead) => new(strategy, "About 3 minutes.", [new Citation("rb-rollback", "rb-rollback", "x")],
            [], new TokenUsage(100, 0, cacheRead, 50), "end_turn", TimeSpan.FromSeconds(2));
        var a = Make("retrieval", 0);
        var b = Make("full-context", 9000);
        List<QaResult> results = [new(qa, "retrieval", a, QaGrader.Grade(qa, a), null), new(qa, "full-context", b, QaGrader.Grade(qa, b), null)];

        var md = Reports.Qa(results, "claude-opus-5-5", "medium", DateTimeOffset.UnixEpoch);

        Assert.Contains("| Metric | `retrieval` | `full-context` |", md);
        Assert.Contains("| Expected sources cited | 1 / 1 | 1 / 1 |", md);
        Assert.Contains("99%", md); // full-context read 9000 of 9100 input tokens from the cache
    }

    [Fact]
    public void Extraction_report_lists_wrong_fields()
    {
        var expected = TestData.ExpectedExtraction()[0];
        var facts = new PostmortemFacts
        {
            Severity = expected.Severity, RootCauseCategory = expected.RootCauseCategory, DetectedBy = expected.DetectedBy,
            MinutesToDetect = expected.MinutesToDetect, MinutesToResolve = 999, ServicesAffected = [.. expected.ServicesAnyOf],
        };

        var md = Reports.Extraction([new ExtractionResult(expected.Id, facts, null, TokenUsage.Zero)], [expected],
            "claude-opus-5-5", "batch", TimeSpan.FromSeconds(90), DateTimeOffset.UnixEpoch);

        Assert.Contains("**5 / 6**", md);
        Assert.Contains("| minutesToResolve |", md);
        Assert.Contains("50% off", md);
    }
}
