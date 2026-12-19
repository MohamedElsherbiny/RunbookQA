using Anthropic;
using Anthropic.Models.Beta.Messages;
using RunbookQA.Core.Corpus;
using RunbookQA.Core.Search;

namespace RunbookQA.Core.Answering;

/// <summary>
/// Retrieval-augmented generation: BM25 picks the most relevant chunks, and only those
/// go to Claude, as search_result blocks. The API supports citations on search
/// results natively, so the answer cites "{docId}#{section}" with no extra prompting.
///
/// Small prompts make it cheap per question, but the answer can only be as good as
/// the search: if the right chunk isn't in the top k, Claude never sees it.
/// </summary>
public sealed class RetrievalAnswerer(AnthropicClient client, Bm25Index index, AnswerOptions options)
    : ClaudeAnswerer(client, options)
{
    private readonly int _topK = options.RetrievalTopK;

    public override string Name => "retrieval";

    protected override ContextBundle BuildContext(string question)
    {
        var hits = index.Search(question, _topK);
        var blocks = hits.Select(h => (BetaContentBlockParam)new BetaSearchResultBlockParam
        {
            Source = h.Chunk.Source,
            Title = $"{h.Chunk.DocTitle}: {h.Chunk.Section}",
            Content = [new BetaTextBlockParam { Text = h.Chunk.Text }],
            Citations = new BetaCitationsConfigParam { Enabled = true },
        }).ToList();
        return new ContextBundle(blocks, hits.Select(h => h.Chunk.Source).ToList());
    }
}

/// <summary>
/// Long context: every document goes to Claude on every question, as citable
/// plain-text documents. Nothing can be missed by a search step, and the corpus is
/// small enough to fit easily.
///
/// The cost is kept down with prompt caching. The documents are identical (and in
/// the same order) on every request, so a cache breakpoint after the last one lets
/// later questions read the whole corpus from the cache at a fraction of the price.
/// </summary>
public sealed class FullContextAnswerer(AnthropicClient client, IReadOnlyList<CorpusDocument> documents, AnswerOptions options)
    : ClaudeAnswerer(client, options)
{
    public override string Name => "full-context";

    protected override ContextBundle BuildContext(string question)
    {
        var blocks = new List<BetaContentBlockParam>();
        for (int i = 0; i < documents.Count; i++)
        {
            var doc = documents[i];
            blocks.Add(new BetaRequestDocumentBlock
            {
                Source = new BetaPlainTextSource { Data = doc.Body },
                Title = doc.Title,
                Context = $"id: {doc.Id}, type: {doc.Type}",
                Citations = new BetaCitationsConfigParam { Enabled = true },
                // Cache everything up to and including the last document.
                CacheControl = i == documents.Count - 1 ? new BetaCacheControlEphemeral() : null,
            });
        }

        // document_index in a citation counts the documents in the request, in order.
        return new ContextBundle(blocks, documents.Select(d => d.Id).ToList(), index => documents[(int)index].Id);
    }
}
