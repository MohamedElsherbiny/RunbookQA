namespace RunbookQA.Core;

/// <summary>Token counts from the API's usage field, summed over one or more requests.</summary>
public sealed record TokenUsage(long Input, long CacheWrite, long CacheRead, long Output)
{
    public static readonly TokenUsage Zero = new(0, 0, 0, 0);

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) =>
        new(a.Input + b.Input, a.CacheWrite + b.CacheWrite, a.CacheRead + b.CacheRead, a.Output + b.Output);

    /// <summary>All input tokens the model read, whatever they were billed at.</summary>
    public long TotalInput => Input + CacheWrite + CacheRead;
}

/// <summary>Prices in US dollars per million tokens.</summary>
public sealed record ModelPrice(decimal Input, decimal Output, decimal CacheWrite, decimal CacheRead);

/// <summary>
/// Turns token usage into dollars. Prices are list prices as of December 2026; check
/// the Anthropic pricing page before relying on them. Cache writes (5-minute TTL)
/// cost 1.25x input. The Message Batches API halves every price.
/// </summary>
public static class Pricing
{
    private static readonly Dictionary<string, ModelPrice> Prices = new()
    {
        ["claude-opus-5-5"] = new(Input: 4.00m, Output: 20.00m, CacheWrite: 5.00m, CacheRead: 0.20m),
        ["claude-sonnet-5-5"] = new(Input: 2.00m, Output: 10.00m, CacheWrite: 2.50m, CacheRead: 0.10m),
    };

    /// <returns>The cost in dollars, or null for a model without a known price.</returns>
    public static decimal? Cost(TokenUsage usage, string model, bool batch = false)
    {
        if (!Prices.TryGetValue(model, out var p)) return null;
        var dollars = (usage.Input * p.Input + usage.CacheWrite * p.CacheWrite
                       + usage.CacheRead * p.CacheRead + usage.Output * p.Output) / 1_000_000m;
        return batch ? dollars / 2 : dollars;
    }
}
