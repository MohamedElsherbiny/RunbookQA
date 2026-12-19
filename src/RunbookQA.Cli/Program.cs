using System.Diagnostics;
using System.Globalization;
using Anthropic;
using RunbookQA.Core;
using RunbookQA.Core.Answering;
using RunbookQA.Core.Corpus;
using RunbookQA.Core.Evals;
using RunbookQA.Core.Extraction;
using RunbookQA.Core.Search;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    PrintUsage();
    return 0;
}

try
{
    var baseDir = AppContext.BaseDirectory;
    var model = Option("--model") ?? "claude-opus-5-5";
    var effort = Option("--effort") ?? "medium";
    var documents = CorpusLoader.LoadDirectory(Option("--corpus") ?? Path.Combine(baseDir, "corpus"));
    var index = new Bm25Index(documents.SelectMany(Chunker.Split));
    var answerOptions = new AnswerOptions(model, effort, RetrievalTopK: int.Parse(Option("--top") ?? "5", CultureInfo.InvariantCulture));

    switch (args[0])
    {
        case "search":
        {
            // Shows what the retrieval strategy would send to Claude. No API key needed.
            var query = Positional("search needs a query, e.g. search \"flush redis\"");
            Console.WriteLine($"{documents.Count} documents, {index.Count} chunks\n");
            foreach (var hit in index.Search(query, answerOptions.RetrievalTopK))
                Console.WriteLine($"{hit.Score,6:0.00}  {hit.Chunk.Source}");
            return 0;
        }

        case "ask":
        {
            var question = Positional("ask needs a question, e.g. ask \"how do I roll back a release?\"");
            var strategy = CreateStrategy(Option("--strategy") ?? "retrieval");
            var answer = await strategy.AnswerAsync(question, cts.Token);

            Console.WriteLine(answer.Text);
            var cost = Pricing.Cost(answer.Usage, model);
            Console.Error.WriteLine(
                $"\n  {answer.Strategy} · {answer.Elapsed.TotalSeconds:0.0} s · {answer.Usage.TotalInput:N0} input tokens " +
                $"({answer.Usage.CacheRead:N0} from cache) · {answer.Usage.Output:N0} output · {(cost is null ? "" : $"${cost:0.0000}")}");
            return 0;
        }

        case "eval":
        {
            var strategyNames = (Option("--strategy") ?? "both") == "both"
                ? new[] { "retrieval", "full-context" }
                : [Option("--strategy")!];
            var cases = QaCase.LoadFile(Path.Combine(baseDir, "evals", "questions.json"));
            if (Option("--case") is { } only) cases = cases.Where(c => c.Id == only).ToList();

            var runner = new QaRunner(strategyNames.Select(CreateStrategy).ToList(), Console.Out);
            var results = await runner.RunAsync(cases, cts.Token);

            var outPath = Option("--out") ?? Path.Combine("evals", "results", "qa-report.md");
            await WriteReport(outPath, Reports.Qa(results, model, effort, DateTimeOffset.UtcNow));
            Console.WriteLine($"\n{results.Count(r => r.Passed)}/{results.Count} passed. Report: {Path.GetFullPath(outPath)}");
            return results.All(r => r.Passed) ? 0 : 1;
        }

        case "extract":
        {
            var postmortems = documents.Where(d => d.Type == "postmortem").ToList();
            if (Option("--doc") is { } docId) postmortems = postmortems.Where(d => d.Id == docId).ToList();

            var extractor = new PostmortemExtractor(new AnthropicClient(), model, effort);
            bool batch = args.Contains("--batch");
            var stopwatch = Stopwatch.StartNew();

            IReadOnlyList<ExtractionResult> results;
            if (batch)
            {
                var poll = TimeSpan.FromSeconds(int.Parse(Option("--poll") ?? "30", CultureInfo.InvariantCulture));
                results = await extractor.ExtractBatchAsync(postmortems, poll, Console.Out, cts.Token);
            }
            else
            {
                var list = new List<ExtractionResult>();
                foreach (var doc in postmortems)
                {
                    Console.Write($"{doc.Id} ... ");
                    var result = await extractor.ExtractAsync(doc, cts.Token);
                    Console.WriteLine(result.Error ?? "ok");
                    list.Add(result);
                }
                results = list;
            }

            var expected = ExpectedFacts.LoadFile(Path.Combine(baseDir, "evals", "extraction-expected.json"));
            var outPath = Option("--out") ?? Path.Combine("evals", "results", "extraction-report.md");
            await WriteReport(outPath, Reports.Extraction(results, expected, model, batch ? "batch" : "sync", stopwatch.Elapsed, DateTimeOffset.UtcNow));

            var jsonPath = Path.ChangeExtension(outPath, ".json");
            await File.WriteAllTextAsync(jsonPath, System.Text.Json.JsonSerializer.Serialize(
                results.Select(r => new { r.DocId, r.Facts, r.Error }), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), cts.Token);

            Console.WriteLine($"\nReport: {Path.GetFullPath(outPath)}\nData:   {Path.GetFullPath(jsonPath)}");
            return results.All(r => r.Error is null) ? 0 : 1;
        }

        default:
            PrintUsage();
            return 2;
    }

    IAnswerStrategy CreateStrategy(string name) => name switch
    {
        "retrieval" => new RetrievalAnswerer(new AnthropicClient(), index, answerOptions),
        "full-context" => new FullContextAnswerer(new AnthropicClient(), documents, answerOptions),
        _ => throw new ArgumentException($"Unknown strategy '{name}'. Use retrieval, full-context or both."),
    };
}
catch (Exception ex) when (ex is not OperationCanceledException)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    return 2;
}

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

string Positional(string error) =>
    args.Length > 1 && !args[1].StartsWith("--") ? args[1] : throw new ArgumentException(error);

async Task WriteReport(string path, string content)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    await File.WriteAllTextAsync(path, content, cts.Token);
}

static void PrintUsage() => Console.WriteLine("""
    RunbookQA: answers on-call questions from runbooks and postmortems, with citations.

      search "<query>"          Show the chunks retrieval would use (no API key needed)
      ask "<question>"          Answer a question
      eval                      Run the QA eval and write a markdown report
      extract                   Extract facts from every postmortem and score them

    Options:
      --strategy <name>         retrieval (default for ask) | full-context | both (default for eval)
      --model <id>              Claude model (default claude-opus-5-5)
      --effort <level>          low | medium | high | max (default medium)
      --top <n>                 Chunks retrieved per question (default 5)
      --case <id>               eval: run one question
      --batch                   extract: use the Message Batches API (50% cheaper, asynchronous)
      --doc <id>                extract: one postmortem only
      --out <path>              Report path (defaults under evals/results/)
      --corpus <folder>         Use another folder of Markdown documents

    Credentials: sign in with `ant auth login`, or set ANTHROPIC_API_KEY.
    """);
