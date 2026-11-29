using System.Text.Json;
using Dayanak.Eval;

// Usage (against a running Dayanak with the sample documents loaded):
//   dotnet run --project eval/Dayanak.Eval -- recall [--url http://localhost:8080]
//   dotnet run --project eval/Dayanak.Eval -- run --providers Ollama,Anthropic [--url ...] [--out eval/results/<date>]
var argv = args.ToList();
string Opt(string name, string fallback) => argv.IndexOf($"--{name}") is var i and >= 0 && i + 1 < argv.Count ? argv[i + 1] : fallback;
var command = argv.FirstOrDefault() ?? "help";
var root = FindRoot();
var questions = JsonSerializer.Deserialize<List<Question>>(File.ReadAllText(Path.Combine(root, "eval", "data", "questions.json")), Json.Options)!;

using var http = new HttpClient { BaseAddress = new Uri(Opt("url", "http://localhost:8080")), Timeout = TimeSpan.FromMinutes(10) };
var client = new DayanakClient(http);
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
var ct = cts.Token;

switch (command)
{
    case "recall":
    {
        var recall = await RecallAsync(ct);
        Console.WriteLine($"recall = {recall:P1}");
        break;
    }
    case "run":
    {
        var providers = Opt("providers", "Ollama").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var outDir = Path.Combine(root, Opt("out", Path.Combine("eval", "results", DateTime.UtcNow.ToString("yyyy-MM-dd"))));
        Directory.CreateDirectory(outDir);
        var path = Path.Combine(outDir, "runs.jsonl");
        var runs = File.Exists(path) ? File.ReadLines(path).Where(l => l.Length > 0).Select(l => JsonSerializer.Deserialize<Run>(l, Json.Options)!).ToList() : [];
        var done = runs.Where(r => r.Error is null).Select(r => (r.QuestionId, r.Provider)).ToHashSet();
        runs.RemoveAll(r => r.Error is not null); // failed calls are retried

        // Sequential on purpose: latency numbers must not include queueing behind our own other questions.
        foreach (var provider in providers)
            foreach (var q in questions.Where(q => !done.Contains((q.Id, provider))))
            {
                var run = await client.AskAsync(q, provider, ct);
                runs.Add(run);
                await File.AppendAllTextAsync(path, JsonSerializer.Serialize(run, Json.Options) + "\n", ct);
                Console.WriteLine($"{provider,-10} {q.Id} {Scoring.Grade(q, run),-11} {run.TotalMs,6} ms");
            }

        var report = Report.Build(questions, runs, await client.DocumentTitlesAsync(ct), await RecallAsync(ct));
        await File.WriteAllTextAsync(Path.Combine(outDir, "report.md"), report, ct);
        Console.WriteLine(report);
        break;
    }
    default:
        Console.WriteLine("Commands: recall [--url U] | run --providers Ollama,Anthropic,OpenAI [--url U] [--out dir]");
        break;
}

// A question counts as found when a returned passage from the right document contains every required fact.
async Task<double> RecallAsync(CancellationToken token)
{
    var titles = await client.DocumentTitlesAsync(token);
    var answerable = questions.Where(q => !q.Trap).ToList();
    var hits = 0;
    foreach (var q in answerable)
    {
        var sources = await client.SearchAsync(q.Q, token);
        var found = sources.Any(s => s.Document == titles.GetValueOrDefault(q.Doc!) &&
            q.Must!.All(g => g.Any(a => Scoring.Normalize(s.Text).Contains(Scoring.Normalize(a), StringComparison.Ordinal))));
        if (found) hits++;
        else Console.WriteLine($"  miss: {q.Id} {q.Q}");
    }
    return (double)hits / answerable.Count;
}

static string FindRoot()
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "eval", "data", "questions.json"))) return dir.FullName;
    throw new DirectoryNotFoundException("Run from inside the repository (eval/data/questions.json not found).");
}
