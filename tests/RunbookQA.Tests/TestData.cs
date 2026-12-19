using RunbookQA.Core.Corpus;
using RunbookQA.Core.Evals;
using RunbookQA.Core.Search;

namespace RunbookQA.Tests;

internal static class TestData
{
    public static readonly IReadOnlyList<CorpusDocument> Documents =
        CorpusLoader.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "corpus"));

    public static readonly Bm25Index Index = new(Documents.SelectMany(Chunker.Split));

    public static IReadOnlyList<QaCase> Questions() =>
        QaCase.LoadFile(Path.Combine(AppContext.BaseDirectory, "evals", "questions.json"));

    public static IReadOnlyList<ExpectedFacts> ExpectedExtraction() =>
        ExpectedFacts.LoadFile(Path.Combine(AppContext.BaseDirectory, "evals", "extraction-expected.json"));
}
