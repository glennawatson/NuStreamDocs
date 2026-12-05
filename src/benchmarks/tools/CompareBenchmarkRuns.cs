// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

#:property TargetFramework=net11.0

using System.Text.Json;
using System.Text.Json.Nodes;

const int PairSize = 2;

const double Percent = 100;

var errors = Console.Error;

if (args.Length < 3 || args.Length % PairSize != 1)
{
    await errors.WriteLineAsync("Usage: CompareBenchmarkRuns OUTPUT.json BASELINE CANDIDATE [BASELINE CANDIDATE ...]");
    return 1;
}

using var stop = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

var token = stop.Token;

try
{
    var runs = new JsonArray();
    var results = new SortedDictionary<string, JsonArray>(StringComparer.Ordinal);
    for (var i = 1; i < args.Length; i += PairSize)
    {
        var before = await ReadRunAsync(args[i], token);
        var after = await ReadRunAsync(args[i + 1], token);
        HashSet<string> expected = new(before.Keys, StringComparer.Ordinal);
        if (!expected.SetEquals(after.Keys) || (runs.Count != 0 && !expected.SetEquals(results.Keys)))
        {
            throw new InvalidDataException("Case names, jobs, runtime and hardware must match across runs.");
        }

        runs.Add((JsonNode)new JsonObject { ["baseline"] = Path.GetFullPath(args[i]), ["candidate"] = Path.GetFullPath(args[i + 1]) });
        foreach (var (key, baseline) in before)
        {
            var candidate = after[key];
            if (baseline.Bytes.HasValue != candidate.Bytes.HasValue)
            {
                throw new InvalidDataException($"Only one side measured allocations for {key}.");
            }

            if (!results.TryGetValue(key, out var observations))
            {
                observations = [];
                results.Add(key, observations);
            }

            observations.Add((JsonNode)new JsonObject
            {
                ["baselineNs"] = baseline.Time,
                ["candidateNs"] = candidate.Time,
                ["timeChangePercent"] = ((candidate.Time / baseline.Time) - 1) * Percent,
                ["baselineBytes"] = baseline.Bytes,
                ["candidateBytes"] = candidate.Bytes,
                ["bytesChange"] = candidate.Bytes - baseline.Bytes,
            });
        }
    }

    var cases = new JsonArray();
    foreach (var (key, pairs) in results)
    {
        List<double> times = [];
        List<double> bytes = [];
        var faster = 0;
        foreach (var pair in pairs)
        {
            var change = (double)pair!["timeChangePercent"]!;
            times.Add(change);
            if (change < 0)
            {
                faster++;
            }

            if (pair["bytesChange"] is JsonNode delta)
            {
                bytes.Add((long)delta);
            }
        }

        cases.Add((JsonNode)new JsonObject
        {
            ["case"] = key, [nameof(pairs)] = pairs, ["fasterPairs"] = faster,
            ["medianPairedTimeChangePercent"] = Median(times),
            ["medianPairedBytesChange"] = bytes.Count == pairs.Count ? Median(bytes) : null,
        });
    }

    var destination = Path.GetFullPath(args[0]);
    var temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
    try
    {
        await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        await using (var writer = new Utf8JsonWriter(output, new() { Indented = true }))
        {
            new JsonObject { [nameof(runs)] = runs, [nameof(cases)] = cases }.WriteTo(writer);
            await writer.FlushAsync(token);
        }

        File.Move(temporary, destination);
    }
    finally
    {
        File.Delete(temporary);
    }

    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException)
{
    await errors.WriteLineAsync(error.Message);
    return 1;
}

static async Task<Dictionary<string, (double Time, long? Bytes)>> ReadRunAsync(string path, CancellationToken token)
{
    Dictionary<string, (double Time, long? Bytes)> cases = [with(StringComparer.Ordinal)];
    var inputPath = Path.GetFullPath(path);
    var selectedFile = new FileInfo(inputPath);

    // A directory input selects its own reports, not files linked from elsewhere.
    var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false, MatchType = MatchType.Win32 };
    var files = selectedFile.Exists
        ? [selectedFile]
        : new DirectoryInfo(inputPath).EnumerateFiles("*-report-full*.json", options);
    foreach (var file in files)
    {
        token.ThrowIfCancellationRequested();
        await using var input = file.OpenRead();
        using var document = await JsonDocument.ParseAsync(input, cancellationToken: token);
        var root = document.RootElement;
        var host = root.GetProperty("HostEnvironmentInfo");
        var identity = $"{host.GetProperty("RuntimeVersion")} | {host.GetProperty("Architecture")} | {host.GetProperty("ProcessorName")} | BDN {host.GetProperty("BenchmarkDotNetVersion")}";
        foreach (var benchmark in root.GetProperty("Benchmarks").EnumerateArray())
        {
            var job = StableJob(benchmark.GetProperty("DisplayInfo").GetString()!);
            var key = $"{benchmark.GetProperty("FullName")} | {job} | {identity}";
            if (!cases.TryAdd(key, ReadMeasurement(benchmark, key)))
            {
                throw new InvalidDataException($"Duplicate case {key}. Pass one export per run.");
            }
        }
    }

    return cases.Count == 0 ? throw new InvalidDataException($"No benchmark results in {path}.") : cases;
}

static string StableJob(string display)
{
    // BenchmarkDotNet assigns a new six-letter ID to unnamed jobs on every invocation.
    const string Prefix = ": Job-";
    const int IdLength = 6;
    var start = display.IndexOf(Prefix, StringComparison.Ordinal);
    if (start < 0)
    {
        return display;
    }

    start += Prefix.Length;
    return display.Length > start + IdLength && display[start + IdLength] == '('
        && !display.AsSpan(start, IdLength).ContainsAnyExceptInRange('A', 'Z')
        ? display.Remove(start, IdLength)
        : display;
}

static (double Time, long? Bytes) ReadMeasurement(JsonElement benchmark, string key)
{
    var statistics = benchmark.GetProperty("Statistics");
    if (statistics.ValueKind != JsonValueKind.Object || !statistics.GetProperty(nameof(Median)).TryGetDouble(out var time) || !double.IsFinite(time) || time <= 0)
    {
        throw new InvalidDataException($"Missing a positive median time for {key}.");
    }

    long? bytes = null;
    if (benchmark.TryGetProperty("Memory", out var memory) && memory.ValueKind == JsonValueKind.Object
        && memory.TryGetProperty("BytesAllocatedPerOperation", out var amount) && amount.TryGetInt64(out var measured))
    {
        bytes = measured;
    }

    return (time, bytes);
}

static double Median(List<double> values)
{
    const int Halves = 2;
    values.Sort();
    var mid = values.Count / Halves;
    return values.Count % Halves == 0 ? (values[mid - 1] + values[mid]) / Halves : values[mid];
}
