# Benchmarks

The [performance overview](../../docs/performance.md) explains the results for
documentation authors. This guide covers the measured workloads and how to run
them. See the [full result tables](results.md) for pipeline, renderer, plugin,
and profiling measurements.

BenchmarkDotNet runs without an external profiler. See [benchmark tools](tools/README.md)
for optional CPU and managed allocation traces, matched before/after comparisons,
and an allocation-site inventory of a Release DLL.

Run the harness from `src/` using the repository's SDK and package configuration:

```bash
dotnet run --project benchmarks/NuStreamDocs.Benchmarks \
  --framework net10.0 --configuration Release -- \
  --filter '*RxuiCorpusBenchmarks*' '*BuildPipelineBenchmarks*' \
  --envVars 'NUSTREAMDOCS_BENCHMARK_RXUI_DOCS:/absolute/path/to/website/docs' \
  --warmupCount 5 --iterationCount 15
```

`RxuiCorpusBenchmarks` reads the ReactiveUI website's `docs` directory from
`NUSTREAMDOCS_BENCHMARK_RXUI_DOCS`. Record its Markdown file count, total bytes, and content fingerprint
with the results. `BuildPipelineBenchmarks` creates synthetic Markdown files
and includes output writes; its measurements are not an I/O-free parser test.

`RxuiCorpusAllocationBenchmarks` measures allocations on the same Markdown files.

See [the allocation ledger](allocations.json) for attributed allocation findings and their measurement limits.
The [production site ledger](production-allocation-sites.json) lists each direct allocation instruction by release assembly, method token and IL offset. Each site row includes benchmark and test counts and bytes. Read its column names before comparing rows. Do not add constructor bytes together: one constructor may call another.
The [method ledger](production-methods.json) includes every compiled production method, even when no workload entered it. Use its benchmark and test entry counts to distinguish an untested path from a method that ran but received no CPU samples. The CsCheck column reports observed entry, not assertion coverage.
The links above show .NET 11. Use the [.NET 10 site ledger](production-allocation-sites-net10.json) and [.NET 10 method ledger](production-methods-net10.json) for that runtime. Join reports only when the frozen release and module version ID match.
The [supplemental allocation ledger](production-supplemental-allocation-sites.json) records sites reached only in diagnostic replays. Those measurements are separate from the official benchmark and test counts.

Use the [production profile](production-profile-by-module.json) to find a module
and the [case ledger](allocations-by-case.json) to select its benchmark.
Time the baseline and changed Release builds without a profiler, alternating
which runs first. Compare output bytes as well as time and allocations. Keep
fixture setup out of the measured interval. A faster helper is not evidence
that a full site builds faster; use the same site and plugin set to test that.
