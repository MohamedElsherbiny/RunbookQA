using RunbookQA.Core.Corpus;
using RunbookQA.Core.Search;

namespace RunbookQA.Tests;

public class CorpusLoaderTests
{
    [Fact]
    public void Parses_front_matter_and_body()
    {
        var doc = CorpusLoader.Parse("---\nid: rb-x\ntitle: \"Hello: world\"\ntype: runbook\n---\n\n# Hello\n\nBody");

        Assert.Equal("rb-x", doc.Id);
        Assert.Equal("Hello: world", doc.Title);
        Assert.Equal("# Hello\n\nBody", doc.Body);
    }

    [Theory]
    [InlineData("# No front matter")]
    [InlineData("---\nid: x\ntitle: t\ntype: runbook\n")]
    [InlineData("---\ntitle: t\ntype: runbook\n---\nbody")]
    public void Rejects_bad_front_matter(string text)
    {
        Assert.Throws<FormatException>(() => CorpusLoader.Parse(text));
    }

    [Fact]
    public void Real_corpus_loads_with_unique_ids_in_stable_order()
    {
        var docs = TestData.Documents;
        Assert.Equal(17, docs.Count);
        Assert.Equal(docs.Count, docs.Select(d => d.Id).Distinct().Count());
        Assert.Equal(docs.Select(d => d.Id).Order(StringComparer.Ordinal), docs.Select(d => d.Id));
    }

    [Fact]
    public void Extraction_labels_cover_exactly_the_postmortems()
    {
        var postmortems = TestData.Documents.Where(d => d.Type == "postmortem").Select(d => d.Id).Order();
        Assert.Equal(postmortems, TestData.ExpectedExtraction().Select(e => e.Id).Order());
    }
}

public class ChunkerTests
{
    private static readonly CorpusDocument Doc = CorpusLoader.Parse("""
        ---
        id: rb-test
        title: Test runbook
        type: runbook
        ---
        # Test runbook

        Intro text.

        ## First steps

        Do this.

        ## Escalation & paging

        Call someone.
        """);

    [Fact]
    public void Splits_on_sections_with_stable_source_ids()
    {
        var chunks = Chunker.Split(Doc);

        Assert.Equal(["rb-test#overview", "rb-test#first-steps", "rb-test#escalation-paging"], chunks.Select(c => c.Source));
        Assert.DoesNotContain("# Test runbook", chunks[0].Text);
    }

    [Fact]
    public void Long_sections_split_between_paragraphs_but_never_inside_code_blocks()
    {
        var code = "```\n" + string.Join("\n\n", Enumerable.Repeat("command --flag value", 40)) + "\n```";
        var body = string.Join("\n\n", Enumerable.Repeat(new string('x', 400), 6)) + "\n\n" + code;
        var doc = CorpusLoader.Parse($"---\nid: d\ntitle: t\ntype: runbook\n---\n## Big\n\n{body}");

        var chunks = Chunker.Split(doc);

        Assert.True(chunks.Count > 1);
        Assert.Equal("d#big-2", chunks[1].Source);
        // Every chunk has an even number of ``` markers, so no code block was cut in half.
        Assert.All(chunks, c => Assert.Equal(1, c.Text.Split("```").Length % 2));
    }
}

public class Bm25Tests
{
    [Theory]
    [InlineData("flushing", "flush")]
    [InlineData("flushed", "flush")]
    [InlineData("timeouts", "timeout")]
    [InlineData("services", "service")]
    [InlineData("access", "access")]
    [InlineData("sev1", "sev1")]
    public void Stemmer_strips_common_endings(string word, string stem)
    {
        Assert.Equal(stem, Bm25Index.Stem(word));
    }

    [Fact]
    public void Rare_terms_outrank_common_ones()
    {
        // "payments-secondary" appears in one runbook; "production" appears almost everywhere.
        var hits = TestData.Index.Search("payments-secondary production", 1);
        Assert.Equal("rb-payment-provider-outage", hits[0].Chunk.DocId);
    }

    [Fact]
    public void Related_runbook_and_postmortem_both_rank_highly()
    {
        var docs = TestData.Index.Search("flush redis database 0", 3).Select(h => h.Chunk.DocId).ToList();
        Assert.Contains("rb-redis-cache", docs);
        Assert.Contains("pm-2026-04-03-redis-sessions", docs);
    }

    [Fact]
    public void Exact_error_messages_find_the_right_runbook()
    {
        var hits = TestData.Index.Search("Invalid column name", 3);
        Assert.Contains(hits, h => h.Chunk.DocId == "rb-database-migrations");
    }

    [Fact]
    public void Query_with_no_known_words_returns_nothing()
    {
        Assert.Empty(TestData.Index.Search("kafka zookeeper", 5));
    }

    /// <summary>
    /// An offline retrieval eval, free to run: for every answerable eval question, are
    /// the documents the answer must cite among the top 5 chunks? A miss means the
    /// retrieval strategy can't pass that question, however good the model is.
    ///
    /// One miss is known and kept on purpose: "What counts as a SEV1?" fails because
    /// "SEV1" appears in every postmortem, so BM25 rates it as a common word, and the
    /// on-call runbook's "Severity levels" section shares no other word with the
    /// question. Embeddings would likely catch it; keyword search can't. The test pins
    /// the exact list, so any change in retrieval quality, better or worse, shows up.
    /// </summary>
    [Fact]
    public void Top_5_retrieval_misses_only_the_known_case()
    {
        var misses = new List<string>();
        foreach (var qa in TestData.Questions().Where(q => q.Answerable))
        {
            var found = TestData.Index.Search(qa.Question, 5).Select(h => h.Chunk.DocId).ToHashSet();
            misses.AddRange(qa.ExpectedSources.Where(s => !found.Contains(s)).Select(s => $"{qa.Id} -> {s}"));
        }
        Assert.Equal(["sev1-definition -> rb-on-call"], misses);
    }
}
