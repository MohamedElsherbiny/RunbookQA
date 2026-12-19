using System.Text.Json;
using RunbookQA.Core.Extraction;

namespace RunbookQA.Core.Evals;

/// <summary>Hand-labelled answers for one postmortem (evals/extraction-expected.json).</summary>
public sealed record ExpectedFacts(
    string Id,
    Severity Severity,
    RootCauseCategory RootCauseCategory,
    DetectionSource DetectedBy,
    int MinutesToDetect,
    int MinutesToResolve,
    IReadOnlyList<string> ServicesAnyOf)
{
    public static IReadOnlyList<ExpectedFacts> LoadFile(string path) =>
        JsonSerializer.Deserialize<List<ExpectedFacts>>(File.ReadAllText(path), Json.Options)
        ?? throw new InvalidOperationException($"{path} has no entries.");
}

public sealed record FieldCheck(string Field, string Expected, string Actual, bool Correct);

/// <summary>
/// Compares extracted facts with the labels, field by field. Durations may be off by a
/// minute (an inclusive or exclusive reading of a timeline). Free-text fields
/// (summary, impact, action items) aren't scored: there is no single right wording.
/// </summary>
public static class ExtractionGrader
{
    public const int MinuteTolerance = 1;

    public static IReadOnlyList<FieldCheck> Grade(ExpectedFacts expected, PostmortemFacts actual)
    {
        bool servicesOk = actual.ServicesAffected.Any(s =>
            expected.ServicesAnyOf.Any(e => s.Contains(e, StringComparison.OrdinalIgnoreCase)));

        return
        [
            new("severity", $"{expected.Severity}", $"{actual.Severity}", expected.Severity == actual.Severity),
            new("rootCauseCategory", $"{expected.RootCauseCategory}", $"{actual.RootCauseCategory}", expected.RootCauseCategory == actual.RootCauseCategory),
            new("detectedBy", $"{expected.DetectedBy}", $"{actual.DetectedBy}", expected.DetectedBy == actual.DetectedBy),
            new("minutesToDetect", $"{expected.MinutesToDetect}", $"{actual.MinutesToDetect}", Math.Abs(expected.MinutesToDetect - actual.MinutesToDetect) <= MinuteTolerance),
            new("minutesToResolve", $"{expected.MinutesToResolve}", $"{actual.MinutesToResolve}", Math.Abs(expected.MinutesToResolve - actual.MinutesToResolve) <= MinuteTolerance),
            new("servicesAffected", string.Join(" or ", expected.ServicesAnyOf), string.Join(", ", actual.ServicesAffected), servicesOk),
        ];
    }
}
