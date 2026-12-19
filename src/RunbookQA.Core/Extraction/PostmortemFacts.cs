using System.Text.Json.Serialization;

namespace RunbookQA.Core.Extraction;

[JsonConverter(typeof(JsonStringEnumConverter<Severity>))]
public enum Severity { SEV1, SEV2, SEV3 }

[JsonConverter(typeof(JsonStringEnumConverter<RootCauseCategory>))]
public enum RootCauseCategory { Deployment, Configuration, Capacity, Dependency, Operational, Data }

[JsonConverter(typeof(JsonStringEnumConverter<DetectionSource>))]
public enum DetectionSource { Alert, CustomerReport, Manual }

/// <summary>
/// The fields pulled out of each postmortem. With structured outputs the API
/// constrains Claude's reply to this class's JSON schema, so the response always
/// parses and the enums can only hold the values listed above. What the fields
/// *mean* (how to count minutes, how to pick a category) is defined in the prompt.
/// </summary>
public sealed class PostmortemFacts
{
    public Severity Severity { get; set; }
    public List<string> ServicesAffected { get; set; } = [];
    public RootCauseCategory RootCauseCategory { get; set; }
    public string RootCauseSummary { get; set; } = "";
    public DetectionSource DetectedBy { get; set; }
    public int MinutesToDetect { get; set; }
    public int MinutesToResolve { get; set; }
    public string CustomerImpact { get; set; } = "";
    public List<string> ActionItems { get; set; } = [];
}

public sealed record ExtractionResult(string DocId, PostmortemFacts? Facts, string? Error, TokenUsage Usage);
