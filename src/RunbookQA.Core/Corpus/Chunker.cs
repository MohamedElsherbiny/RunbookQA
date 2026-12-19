using System.Text;
using System.Text.RegularExpressions;

namespace RunbookQA.Core.Corpus;

/// <param name="Source">Stable id used in citations: "{docId}#{section-slug}" (plus "-2", "-3" for split sections).</param>
public sealed record Chunk(string Source, string DocId, string DocTitle, string Section, string Text);

/// <summary>
/// Splits documents into chunks along their "## " sections. Runbooks are written
/// as one task per section, so a section is the natural unit to retrieve and cite.
/// Sections longer than <see cref="MaxChars"/> are split between paragraphs, never
/// inside a code block, so a command is never cut in half.
/// </summary>
public static partial class Chunker
{
    public const int MaxChars = 1500;

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonSlug();

    public static IReadOnlyList<Chunk> Split(CorpusDocument doc)
    {
        var chunks = new List<Chunk>();
        var section = "Overview";
        var buffer = new StringBuilder();

        void Flush()
        {
            var text = buffer.ToString().Trim();
            buffer.Clear();
            if (text.Length == 0) return;

            var pieces = SplitLong(text);
            for (int i = 0; i < pieces.Count; i++)
            {
                var slug = Slug(section) + (i == 0 ? "" : $"-{i + 1}");
                chunks.Add(new Chunk($"{doc.Id}#{slug}", doc.Id, doc.Title, section, pieces[i]));
            }
        }

        foreach (var line in doc.Body.Split('\n'))
        {
            if (line.StartsWith("## "))
            {
                Flush();
                section = line[3..].Trim();
            }
            else if (!line.StartsWith("# ")) // the H1 repeats the title, which every chunk already carries
            {
                buffer.AppendLine(line);
            }
        }
        Flush();
        return chunks;
    }

    private static List<string> SplitLong(string text)
    {
        if (text.Length <= MaxChars) return [text];

        // Paragraphs are separated by blank lines, except inside ``` code fences.
        var paragraphs = new List<string>();
        var current = new StringBuilder();
        bool inFence = false;
        foreach (var line in text.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```")) inFence = !inFence;
            if (!inFence && line.Trim().Length == 0 && current.Length > 0)
            {
                paragraphs.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.AppendLine(line);
            }
        }
        if (current.Length > 0) paragraphs.Add(current.ToString().Trim());

        // Pack paragraphs into pieces of at most MaxChars (a single huge paragraph stays whole).
        var pieces = new List<string>();
        var piece = new StringBuilder();
        foreach (var p in paragraphs)
        {
            if (piece.Length > 0 && piece.Length + p.Length + 2 > MaxChars)
            {
                pieces.Add(piece.ToString().Trim());
                piece.Clear();
            }
            piece.Append(p).Append("\n\n");
        }
        if (piece.Length > 0) pieces.Add(piece.ToString().Trim());
        return pieces;
    }

    public static string Slug(string heading) => NonSlug().Replace(heading.ToLowerInvariant(), "-").Trim('-');
}
