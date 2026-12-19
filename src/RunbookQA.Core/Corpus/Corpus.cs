namespace RunbookQA.Core.Corpus;

public sealed record CorpusDocument(
    string Id,
    string Title,
    string Type,      // "runbook" or "postmortem"
    string Body,
    IReadOnlyDictionary<string, string> Metadata);

/// <summary>
/// Loads Markdown files with a small front-matter header:
/// <code>
/// ---
/// id: rb-rollback
/// title: Rolling back a release
/// type: runbook
/// ---
/// </code>
/// Documents are sorted by id so every request lists them in the same order.
/// That matters for prompt caching: any change in order changes the prompt prefix.
/// </summary>
public static class CorpusLoader
{
    public static IReadOnlyList<CorpusDocument> LoadDirectory(string root)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Corpus folder not found: {root}");

        return Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Select(path => Parse(File.ReadAllText(path), path))
            .OrderBy(d => d.Id, StringComparer.Ordinal)
            .ToList();
    }

    public static CorpusDocument Parse(string text, string origin = "(text)")
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length == 0 || lines[0].Trim() != "---")
            throw new FormatException($"{origin}: missing front matter.");

        var end = Array.FindIndex(lines, 1, l => l.Trim() == "---");
        if (end < 0)
            throw new FormatException($"{origin}: front matter is not closed with '---'.");

        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines[1..end])
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            metadata[line[..colon].Trim()] = line[(colon + 1)..].Trim().Trim('"');
        }

        string Require(string key) => metadata.TryGetValue(key, out var v) && v.Length > 0
            ? v
            : throw new FormatException($"{origin}: front matter needs '{key}'.");

        return new CorpusDocument(
            Require("id"),
            Require("title"),
            Require("type"),
            string.Join('\n', lines[(end + 1)..]).Trim(),
            metadata);
    }
}
