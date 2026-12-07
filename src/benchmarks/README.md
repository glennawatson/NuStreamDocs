# Benchmarks

The [performance overview](../../docs/performance.md) explains the results for
documentation authors. This guide covers the measured workloads and how to run
them. See the [full result tables](results.md) for pipeline, renderer, plugin,
and profiling measurements.

Run the harness from `src/` using the repository's SDK and package configuration:

```bash
dotnet run --project benchmarks/NuStreamDocs.Benchmarks \
  --framework net11.0 --configuration Release -- \
  --filter '*RxuiCorpusBenchmarks*' '*BuildPipelineBenchmarks*' \
  --envVars 'NUSTREAMDOCS_BENCHMARK_RXUI_DOCS:/absolute/path/to/website/docs' \
  --warmupCount 5 --iterationCount 15
```

Pass `--framework net10.0` to measure on .NET 10. `RxuiCorpusBenchmarks` reads
the ReactiveUI website `docs` directory from `NUSTREAMDOCS_BENCHMARK_RXUI_DOCS`.
Record its Markdown file count, total bytes, and content fingerprint with the
results. `BuildPipelineBenchmarks` creates synthetic Markdown files and includes
output writes; its measurements are not an I/O-free parser test.

`RxuiCorpusAllocationBenchmarks` measures allocations on the same Markdown files.

## EventPipe traces

BenchmarkDotNet runs without an external profiler by default. Pass `--eventpipe`
first after `--` to collect CPU and verbose GC EventPipe `.nettrace` files in a
separate worker pass after the unprofiled timing iterations:

```bash
dotnet run --project benchmarks/NuStreamDocs.Benchmarks \
  --framework net11.0 --configuration Release -- \
  --eventpipe --filter '*CachedPageScanBenchmarks*'
```

Inspect a recorded `.nettrace` file with the repository report tools from `src/`:

```bash
dotnet run --project tools/NuStreamDocs.CpuReport --configuration Release --framework net11.0 -- "path/to/case.nettrace" 15
dotnet run --project tools/NuStreamDocs.AllocReport --configuration Release --framework net11.0 -- "path/to/case.nettrace" 15
```

Time baseline and candidate Release builds without a profiler, alternating which
runs first. Compare output bytes as well as time and allocations, and keep
fixture setup out of the measured interval. A faster helper is not evidence that
a full site builds faster; test that with the same site and plugin set.
