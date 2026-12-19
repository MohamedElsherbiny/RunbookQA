# RunbookQA

[![CI](https://github.com/MohamedElsherbiny/RunbookQA/actions/workflows/ci.yml/badge.svg)](https://github.com/MohamedElsherbiny/RunbookQA/actions/workflows/ci.yml)

Answers on-call engineers' questions from a team's runbooks and incident postmortems, using Claude. Every answer cites the passages it relies on, and when the docs don't cover a question it says so instead of guessing. A second tool pulls structured facts out of postmortems in bulk with the Message Batches API.

It is built to compare two ways of giving a model your documents:

| | Retrieval | Full context |
|---|---|---|
| What Claude sees | The 5 best-matching sections, picked by BM25 keyword search | Every document, every time |
| Citations | `search_result` blocks, cited as `doc-id#section` | Plain-text documents, cited by document |
| Cost control | Small prompts | Prompt caching: the corpus is read from the cache after the first question |
| Weak spot | Can only answer from what search finds | Cost and latency grow with the corpus |

The eval runs the same 15 questions through both and reports accuracy, citation correctness, latency and cost side by side.

Companion project to [DevOpsMcp](https://github.com/MohamedElsherbiny/DevOpsMcp): the fictional online shop is the same, and its December incident has a precedent in these postmortems.

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet test                                                         # 40 tests, no API key needed
dotnet run --project src/RunbookQA.Cli -- search "flush redis"      # what retrieval would send to Claude
```

The commands that call Claude need API access: sign in with Anthropic's `ant` CLI (`ant auth login`) or set `ANTHROPIC_API_KEY`.

```bash
dotnet run --project src/RunbookQA.Cli -- ask "Can I flush Redis database 0?"
dotnet run --project src/RunbookQA.Cli -- ask "Can I flush Redis database 0?" --strategy full-context
dotnet run --project src/RunbookQA.Cli -- eval                      # both strategies → evals/results/qa-report.md
dotnet run --project src/RunbookQA.Cli -- extract --batch           # → evals/results/extraction-report.md
```

Illustrative answer shape (not real output; see the eval report for actual answers):

```
No. Database 0 holds customer sessions and carts; flushing it logs every customer out. [1]
Flush database 2 (the product catalogue) instead, always passing -n 2:
  redis-cli ... -n 2 FLUSHDB [1]
This happened in April 2026, when FLUSHDB ran without -n and logged out about 14,000 customers. [2]

Sources:
[1] rb-redis-cache#overview
[2] pm-2026-04-03-redis-sessions#summary
```

## How it works

```mermaid
flowchart LR
    Q[Question] --> S{Strategy}
    S -->|retrieval| B[BM25 search<br/>over 85 chunks] --> R[Top 5 sections as<br/>search_result blocks]
    S -->|full-context| D[All 17 documents<br/>cache breakpoint after the last]
    R --> C[Claude<br/>citations on]
    D --> C
    C --> A[Answer with numbered<br/>citations and sources]
```

**Chunking.** Runbooks are written as one task per `##` section, so a section is the unit that's retrieved and cited. Long sections are split between paragraphs, never inside a code block, so a command is never cut in half.

**Search.** [Okapi BM25](https://en.wikipedia.org/wiki/Okapi_BM25), written by hand in [Bm25Index.cs](src/RunbookQA.Core/Search/Bm25Index.cs), with a deliberately simple stemmer. Runbook questions are full of exact identifiers (flag names, error messages, service names) that keyword search matches well, and every ranking can be explained. The trade-off is no synonyms; see the known miss below.

**Citations.** Both strategies turn on the API's native citations. Retrieval sends `search_result` blocks whose `source` is `doc-id#section`, so citations point at a section. Full context sends plain-text documents, and citations point at the document by position. The answer text gets `[n]` markers and a source list either way.

**Caching.** Full context sends the 17 documents in the same order every time (sorted by id) with a cache breakpoint after the last one. The first question writes the cache; later questions within five minutes read it at a small fraction of the input price. The report shows the share of input tokens read from cache.

**Extraction.** [PostmortemExtractor](src/RunbookQA.Core/Extraction/PostmortemExtractor.cs) uses structured outputs: the API constrains the reply to the JSON schema of `PostmortemFacts`, so it always parses and enum fields can only take valid values. Run it one request at a time, or with `--batch` as one Message Batch at half the price. Batch results come back in any order, so they're matched by `custom_id`.

## Evals

### Question answering: `eval`

[evals/questions.json](evals/questions.json) has 15 questions. 13 are answerable, each with the documents the answer must cite and the facts it must contain (as regexes). 2 aren't answerable from the docs, and the right response is to say so.

A question passes only if the answer has the facts **and** cites the expected documents. A right answer without its source fails: engineers will follow the link. Grading is deterministic (no model judges the model), so results are free to re-check and every failure can be explained.

### Extraction: `extract`

[evals/extraction-expected.json](evals/extraction-expected.json) holds hand-labelled answers for the 8 postmortems. Six fields are scored: severity, root cause category, how it was detected, minutes to detect, minutes to resolve (±1 minute), and the affected service. The timelines are written so the arithmetic matters: one incident spans several days, and two have later events (switching back, clean-up) that shouldn't count towards time to resolve.

### Retrieval, offline

A unit test runs every answerable eval question through BM25 and checks that the documents it must cite are in the top 5. It currently finds 13 of 14. The miss is pinned in the test so any change shows up: *"What counts as a SEV1?"* fails because "SEV1" appears in every postmortem, so BM25 rates it as common, and the on-call runbook's "Severity levels" section shares no other word with the question. The full-context strategy doesn't have this problem, and the eval report shows what it costs retrieval.

**Results:** [QA report](evals/results/qa-report.md) · [extraction report](evals/results/extraction-report.md)

## Design decisions

- **Two strategies behind one interface.** Both inherit the same Claude call ([ClaudeAnswerer.cs](src/RunbookQA.Core/Answering/ClaudeAnswerer.cs)) and differ only in the context they add, so the comparison is fair.
- **Citations are graded, not just requested.** The eval checks *which* documents were cited, which catches answers that are right by luck or from general knowledge.
- **Saying "not covered" is a feature.** The system prompt forbids filling gaps from general knowledge, and two eval questions check it.
- **Meaning goes in the prompt, shape goes in the schema.** The schema guarantees valid JSON and enum values; the prompt defines what each field means (how to count minutes, how to choose a category). One thing I learned building it: the C# SDK names enum values in snake_case in the schema (`customer_report`), so the prompt uses the same names. A mismatch would show the model two vocabularies.
- **Cost is measured, not estimated.** Every answer records input, cache write, cache read and output tokens, and [Pricing.cs](src/RunbookQA.Core/Pricing.cs) turns them into dollars (prices as of December 2026; check Anthropic's pricing page).
- **Tested without the API.** A fake HTTP handler plays back scripted API responses, so the tests check the real request bodies (search results, cache breakpoints, JSON schema, batch requests) and the response handling (citation mapping, out-of-order batch results, refusals).

## The corpus

[corpus/](corpus/) holds 9 runbooks and 8 postmortems for a fictional online shop. Payment providers use Microsoft's standard fictional names (Contoso, Fabrikam). Point `--corpus` at your own folder of Markdown files with the same front matter (`id`, `title`, `type`) to try it on real docs.

## Project layout

```
src/RunbookQA.Core     corpus loading, chunking, BM25, answer strategies, extraction, evals, pricing
src/RunbookQA.Cli      search / ask / eval / extract commands
tests/RunbookQA.Tests  xUnit: chunking, BM25, scripted API tests, graders, reports
corpus/                runbooks and postmortems (Markdown with front matter)
evals/                 questions, extraction labels, reports
```

## License

MIT
