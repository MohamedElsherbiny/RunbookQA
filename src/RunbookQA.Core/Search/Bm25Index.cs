using System.Text.RegularExpressions;
using RunbookQA.Core.Corpus;

namespace RunbookQA.Core.Search;

public sealed record SearchHit(Chunk Chunk, double Score);

/// <summary>
/// Okapi BM25 keyword ranking, the scoring used by Lucene and Elasticsearch by default.
///
/// For each query term, a chunk earns:
///
///     idf(term) * tf * (k1 + 1) / (tf + k1 * (1 - b + b * length / averageLength))
///
///  - idf rewards rare terms: "flushdb" matters more than "service".
///  - tf is how often the term appears in the chunk; the k1 part makes extra
///    repetitions count less and less (saturation).
///  - b normalises for length, so long chunks don't win just by containing more words.
///
/// Why keywords and not embeddings? Runbook questions are full of exact identifiers
/// (flag names, error messages, service names) that keyword search matches well,
/// there are no extra services or keys, and every ranking can be explained. The
/// trade-off is no synonyms: "logged out" won't match "sessions" unless both appear.
/// </summary>
public sealed partial class Bm25Index
{
    private const double K1 = 1.2;
    private const double B = 0.75;

    private static readonly HashSet<string> StopWords =
    [
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "do", "does", "for", "from", "how", "i", "if",
        "in", "into", "is", "it", "its", "of", "on", "or", "our", "should", "so", "that", "the", "their", "then",
        "there", "this", "to", "was", "we", "what", "when", "where", "which", "who", "why", "will", "with", "you",
    ];

    [GeneratedRegex(@"[a-z0-9]+")]
    private static partial Regex Word();

    private readonly IReadOnlyList<Chunk> _chunks;
    private readonly List<Dictionary<string, int>> _termCounts = [];
    private readonly List<int> _lengths = [];
    private readonly Dictionary<string, int> _documentFrequency = [];
    private readonly double _averageLength;

    public Bm25Index(IEnumerable<Chunk> chunks)
    {
        _chunks = chunks.ToList();
        foreach (var chunk in _chunks)
        {
            // Title and section are indexed with the text: they describe what the chunk is about.
            var terms = Tokenize($"{chunk.DocTitle} {chunk.Section} {chunk.Text}");
            var counts = terms.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
            _termCounts.Add(counts);
            _lengths.Add(terms.Count);
            foreach (var term in counts.Keys)
                _documentFrequency[term] = _documentFrequency.GetValueOrDefault(term) + 1;
        }
        _averageLength = _lengths.Count == 0 ? 0 : _lengths.Average();
    }

    public int Count => _chunks.Count;

    public IReadOnlyList<SearchHit> Search(string query, int top)
    {
        var queryTerms = Tokenize(query).Distinct().ToList();
        int n = _chunks.Count;

        var hits = new List<SearchHit>();
        for (int i = 0; i < n; i++)
        {
            double score = 0;
            foreach (var term in queryTerms)
            {
                if (!_termCounts[i].TryGetValue(term, out var tf)) continue;
                var df = _documentFrequency[term];
                var idf = Math.Log(1 + (n - df + 0.5) / (df + 0.5));
                score += idf * tf * (K1 + 1) / (tf + K1 * (1 - B + B * _lengths[i] / _averageLength));
            }
            if (score > 0) hits.Add(new SearchHit(_chunks[i], score));
        }

        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Chunk.Source, StringComparer.Ordinal).Take(top).ToList();
    }

    /// <summary>Lower-case words and numbers, minus stop words, with a light suffix-stripping stemmer.</summary>
    public static List<string> Tokenize(string text) =>
        Word().Matches(text.ToLowerInvariant())
            .Select(m => Stem(m.Value))
            .Where(t => t.Length > 1 && !StopWords.Contains(t))
            .ToList();

    /// <summary>
    /// Strips common English endings so "flushing" and "flushed" become "flush", and
    /// "timeouts" becomes "timeout". Much cruder than Porter stemming, but predictable
    /// and easy to test. It deliberately leaves "es" alone: stripping it would turn
    /// "services" into "servic" while "service" stays as it is, so they'd stop matching.
    /// </summary>
    internal static string Stem(string word)
    {
        if (word.Length <= 4 || word.Any(char.IsDigit)) return word;
        if (word.EndsWith("ing") && word.Length >= 7) return word[..^3];
        if (word.EndsWith("ed") && word.Length >= 6) return word[..^2];
        if (word.EndsWith('s') && !word.EndsWith("ss")) return word[..^1];
        return word;
    }
}
