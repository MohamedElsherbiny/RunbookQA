using System.Globalization;
using System.Text;
using RunbookQA.Core.Extraction;

namespace RunbookQA.Core.Evals;

public static class Reports
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Qa(IReadOnlyList<QaResult> results, string model, string effort, DateTimeOffset runAt)
    {
        var strategies = results.Select(r => r.Strategy).Distinct().ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# RunbookQA: question answering eval");
        sb.AppendLine();
        sb.AppendLine(Inv, $"Run {runAt:yyyy-MM-dd HH:mm} UTC · model `{model}` · effort `{effort}`");
        sb.AppendLine();

        // Summary: one column per strategy.
        sb.AppendLine("| Metric | " + string.Join(" | ", strategies.Select(s => $"`{s}`")) + " |");
        sb.AppendLine("|---|" + string.Concat(strategies.Select(_ => "---|")));
        void Row(string metric, Func<List<QaResult>, string> value) =>
            sb.AppendLine($"| {metric} | " + string.Join(" | ", strategies.Select(s => value(results.Where(r => r.Strategy == s).ToList()))) + " |");

        Row("Cases passed", rs => $"**{rs.Count(r => r.Passed)} / {rs.Count}**");
        Row("Expected sources cited", rs =>
        {
            var graded = rs.Where(r => r.Grade is not null && r.Case.Answerable).ToList();
            int expected = graded.Sum(r => r.Case.ExpectedSources.Count);
            int cited = expected - graded.Sum(r => r.Grade!.UncitedSources.Count);
            return $"{cited} / {expected}";
        });
        Row("Unanswerable questions declined", rs =>
        {
            var u = rs.Where(r => !r.Case.Answerable).ToList();
            return $"{u.Count(r => r.Grade?.Declined == true)} / {u.Count}";
        });
        Row("Errors", rs => $"{rs.Count(r => r.Error is not null)}");
        Row("Avg latency", rs => Avg(rs, a => a.Elapsed.TotalSeconds, "0.0' s'"));
        Row("Avg input tokens per question", rs => Avg(rs, a => a.Usage.TotalInput, "N0"));
        Row("Input read from cache", rs =>
        {
            var answers = rs.Where(r => r.Answer is not null).Select(r => r.Answer!).ToList();
            long total = answers.Sum(a => a.Usage.TotalInput);
            return total == 0 ? "-" : (answers.Sum(a => a.Usage.CacheRead) * 100.0 / total).ToString("0", Inv) + "%";
        });
        Row("Cost of this run", rs => Money(rs, model, perThousand: false));
        Row("Cost per 1,000 questions", rs => Money(rs, model, perThousand: true));
        sb.AppendLine();

        sb.AppendLine("| # | Case | " + string.Join(" | ", strategies.Select(s => $"`{s}`")) + " |");
        sb.AppendLine("|---|---|" + string.Concat(strategies.Select(_ => "---|")));
        var cases = results.Select(r => r.Case).DistinctBy(c => c.Id).ToList();
        for (int i = 0; i < cases.Count; i++)
        {
            var cells = strategies.Select(s =>
            {
                var r = results.Single(x => x.Strategy == s && x.Case.Id == cases[i].Id);
                return r.Error is not null ? "⚠️ error" : r.Passed ? "✅" : "❌";
            });
            sb.AppendLine(Inv, $"| {i + 1} | `{cases[i].Id}`{(cases[i].Answerable ? "" : " (unanswerable)")} | {string.Join(" | ", cells)} |");
        }
        sb.AppendLine();

        sb.AppendLine("## Answers");
        sb.AppendLine();
        foreach (var qa in cases)
        {
            sb.AppendLine(Inv, $"### `{qa.Id}`: {qa.Question}");
            sb.AppendLine();
            foreach (var r in results.Where(x => x.Case.Id == qa.Id))
            {
                sb.AppendLine(Inv, $"<details><summary><code>{r.Strategy}</code>: {(r.Error is not null ? "error" : r.Passed ? "pass" : "fail")}</summary>");
                sb.AppendLine();
                if (r.Error is not null)
                {
                    sb.AppendLine(Inv, $"Error: `{r.Error}`");
                }
                else
                {
                    var g = r.Grade!;
                    if (g.MissedFacts.Count > 0) sb.AppendLine(Inv, $"- Missed facts: {string.Join(", ", g.MissedFacts.Select(f => $"`{f}`"))}");
                    if (g.UncitedSources.Count > 0) sb.AppendLine(Inv, $"- Expected sources not cited: {string.Join(", ", g.UncitedSources)}");
                    if (g.Declined == false) sb.AppendLine("- Should have said the docs don't cover this");
                    sb.AppendLine();
                    foreach (var line in r.Answer!.Text.Split('\n')) sb.AppendLine("> " + line.TrimEnd());
                }
                sb.AppendLine();
                sb.AppendLine("</details>");
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    public static string Extraction(
        IReadOnlyList<ExtractionResult> results, IReadOnlyList<ExpectedFacts> expected,
        string model, string mode, TimeSpan elapsed, DateTimeOffset runAt)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# RunbookQA: postmortem extraction eval");
        sb.AppendLine();
        sb.AppendLine(Inv, $"Run {runAt:yyyy-MM-dd HH:mm} UTC · model `{model}` · mode `{mode}` · {elapsed.TotalSeconds:0} s wall time");
        sb.AppendLine();

        var checks = new List<(string DocId, FieldCheck Check)>();
        foreach (var r in results)
        {
            var exp = expected.FirstOrDefault(e => e.Id == r.DocId);
            if (exp is null || r.Facts is null) continue;
            checks.AddRange(ExtractionGrader.Grade(exp, r.Facts).Select(c => (r.DocId, c)));
        }

        var usage = results.Aggregate(TokenUsage.Zero, (sum, r) => sum + r.Usage);
        var cost = Pricing.Cost(usage, model, batch: mode == "batch");

        sb.AppendLine("| Metric | Result |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(Inv, $"| Documents extracted | {results.Count(r => r.Facts is not null)} / {results.Count} |");
        sb.AppendLine(Inv, $"| Fields correct | **{checks.Count(c => c.Check.Correct)} / {checks.Count}** |");
        foreach (var field in checks.GroupBy(c => c.Check.Field))
            sb.AppendLine(Inv, $"| &nbsp;&nbsp;{field.Key} | {field.Count(c => c.Check.Correct)} / {field.Count()} |");
        sb.AppendLine(Inv, $"| Tokens (input / output) | {usage.TotalInput:N0} / {usage.Output:N0} |");
        sb.AppendLine(Inv, $"| Cost | {(cost is null ? "unknown model price" : cost.Value.ToString("$0.0000", Inv))}{(mode == "batch" ? " (batch: 50% off)" : "")} |");
        sb.AppendLine();

        var wrong = checks.Where(c => !c.Check.Correct).ToList();
        sb.AppendLine("## Incorrect fields");
        sb.AppendLine();
        if (wrong.Count == 0)
        {
            sb.AppendLine("None.");
        }
        else
        {
            sb.AppendLine("| Postmortem | Field | Expected | Extracted |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var (docId, c) in wrong)
                sb.AppendLine(Inv, $"| `{docId}` | {c.Field} | {c.Expected} | {c.Actual} |");
        }

        var failed = results.Where(r => r.Error is not null).ToList();
        if (failed.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Errors");
            sb.AppendLine();
            foreach (var r in failed) sb.AppendLine(Inv, $"- `{r.DocId}`: {r.Error}");
        }
        return sb.ToString();
    }

    private static string Avg(List<QaResult> rs, Func<Answering.Answer, double> value, string format)
    {
        var answers = rs.Where(r => r.Answer is not null).Select(r => value(r.Answer!)).ToList();
        return answers.Count == 0 ? "-" : answers.Average().ToString(format, Inv);
    }

    private static string Money(List<QaResult> rs, string model, bool perThousand)
    {
        var answers = rs.Where(r => r.Answer is not null).ToList();
        if (answers.Count == 0) return "-";
        var cost = Pricing.Cost(answers.Aggregate(TokenUsage.Zero, (s, r) => s + r.Answer!.Usage), model);
        if (cost is null) return "unknown model price";
        return (perThousand ? cost.Value / answers.Count * 1000 : cost.Value).ToString("$0.00", Inv);
    }
}
