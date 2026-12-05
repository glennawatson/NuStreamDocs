# Benchmark tools

Run these commands from `src/`. The benchmark host supports .NET 10 and 11.
The two file-based analysis tools use the .NET 11 SDK and can read either runtime's output.

## Run without a profiler

```sh
dotnet run --project benchmarks/NuStreamDocs.Benchmarks -c Release -f net11.0 -- \
  --filter '*FontsourcePathBenchmarks*' --artifacts ../artifacts/font-timing --exporters json
```

This runs standard BenchmarkDotNet. No profiler installation or tracing service
is needed. Use the timing results and the memory diagnoser's managed bytes per
operation for before/after comparisons. Pass the JSON exports directly to
`CompareBenchmarkRuns.cs`. CPU and allocation **stacks** are a separate, optional step.
Run one benchmark host at a time per checkout. Even with different artifact
directories, BenchmarkDotNet can share generated build files in that checkout.

## Capture CPU and allocation stacks together

```sh
dotnet run --project benchmarks/NuStreamDocs.Benchmarks -c Release -f net11.0 -- \
  --eventpipe --filter '*FontsourcePathBenchmarks*' \
  --artifacts ../artifacts/font-net11 --exporters json
```

Put `--eventpipe` first after `--`. BenchmarkDotNet takes the measurements, then
runs a separate worker with CPU sampling and verbose GC events enabled. It writes
a `.nettrace` for each case under the artifact directory. Use a new directory
for each run. Repeat with `-f net10.0` for the other runtime. Do not use
`--inProcess`: the worker, not the CLI process, is the profiling target.

Read the **same** trace twice. Replace the example filename with the actual
`.nettrace` path printed or written by the run:

```sh
dotnet run --project tools/NuStreamDocs.CpuReport -c Release -f net11.0 -- "path/to/case.nettrace" 15
dotnet run --project tools/NuStreamDocs.AllocReport -c Release -f net11.0 -- "path/to/case.nettrace" 15
```

Use the timing and `Allocated` columns for time and managed bytes per operation.
`Allocated` comes from the benchmark process's GC allocation counter, not from
the trace. Use the stacks to locate work: concurrent thread samples can include
waits, and allocation ticks sample bytes, not every object. Neither report
measures retained heap size. A short case may produce no workload allocation ticks.
Omit `--eventpipe` for a plain run, including the phase and renderer benchmarks.

## Choose a workload

Pass a class or method pattern to `--filter`. Use `--list flat` to discover
benchmarks, or use the [module map](../module-feature-coverage.json) for a
production entry point. The [allocation ledger](../allocations.json) records
which historical measurements used individual methods, pipeline phases or whole sites.

| What changed | Benchmark filters |
| --- | --- |
| Font family normalization, stylesheet URLs, offline resolution | `*GoogleFontUrlBenchmarks*`, `*FontsourcePathBenchmarks*`, `*CachedFontProviderBenchmarks*` |
| Navigation discovery, unchanged refresh, sidebar rendering and whole builds | `*BuildNavigationTree*`, `*NavRefreshBenchmarks*`, `*NavRenderBenchmarks*`, `*BuildPipelineBenchmarks*` |
| Rooted and relative URLs, Unicode and malformed paths, link deduplication | `*ServedRouteBenchmarks*`, `*ServedSiteRouteBenchmarks*`, `*RelativeAssetPathBenchmarks*`, `*LinkValidationTargetsBenchmarks*`, `*LinkDiagnosticDeduplicationBenchmarks*` |
| Writer leases, HTML escaping, syntax highlighting and icon matching | `*ColdPageWriterBenchmarks*`, `*PageWriterRentalBenchmarks*`, `*HtmlEscapeBenchmarks*`, `*HighlightFirstUseBenchmarks*`, `*HighlightAliasBenchmarks*`, `*HighlightBenchmarks*`, `*IconShortcodeBenchmarks*` |
| Markdown block scratch, tabs and reference definitions | `*MarkdownBlockBufferBenchmarks*`, `*MarkdownIndentationBenchmarks*`, `*MarkdownReferenceRewriteBenchmarks*` |
| Bibliography in prose and code, redirects, default headers and privacy failures | `*BibliographyBenchmarks*`, `*RedirectFileWriterBenchmarks*`, `*PrivacyFailureMessageBenchmarks*`, `*PrivacyCachePublicationBenchmarks*` |
| Search HTML extraction and index finalization | `*HtmlTextExtractorBenchmarks*`, `*SearchIndexFinalizationBenchmarks*`, `*PagefindSitePreparationBenchmarks*` |
| Blog post scanning, minification and export | `*BlogPostScanBenchmarks*`, `*StylesheetMinificationBenchmarks*`, `*SphinxInventoryBenchmarks*`, `*PrintExportBenchmarks*` |
| Cached and incremental builds, contributor data and generated pages | `*CachedPageScanBenchmarks*`, `*BuildManifestBenchmarks*`, `*WatchedPageBuildBenchmarks*`, `*GitLogBenchmarks*`, `*GitHubReleasePageBenchmarks*`, `*CSharpApiGeneratorBenchmarks*`, `*LocalAssemblyFallbackBenchmarks*`, `*PipelineSyntheticPagesBenchmarks*` |
| Document rewriting, heading lookup and publication | `*AutorefsRewriterBenchmarks*`, `*HeadingIdScannerBenchmarks*`, `*TocBenchmarks*`, `*MarkdownAuthoringBenchmarks*`, `*AuditBenchmarks*` |
| Inline and block tag parsing, and full tag-page synthesis | `*TagsFrontmatterBenchmarks*`, `*TagsPluginBenchmarks*` |

For a self-contained navigation run, select `*BuildPipelineBenchmarks.BuildNavigationTree*`.
For the real-site case, select `*RxuiCorpusBenchmarks.BuildNavigationTree*` and
pass `--envVars NUSTREAMDOCS_BENCHMARK_RXUI_DOCS:/absolute/path/to/website/docs`.
The site route benchmark uses the same environment variable. Use the same checkout
on both sides. For first-use lexer timing, keep the
benchmark's default cold-start job: each observation needs a fresh process.
That case reports first-use time only in a plain run. A memory diagnoser's
additional iteration would see an initialized registry instead.
The Markdown block-cache benchmark measures cold scratch rather than cold JIT.
Its cold case clears the block cache between iterations after preparing the
source and warming the renderer. Both cases reuse their HTML output buffer.

## Compare matched runs

Run identical filters with `--exporters json` on both revisions. Alternate which
revision runs first in each pair. Pass each pair to the tool in **baseline,
candidate** order, regardless of execution order:

```sh
dotnet run --file benchmarks/tools/CompareBenchmarkRuns.cs -- ../artifacts/comparison.json \
  ../artifacts/base-1/results ../artifacts/change-1/results \
  ../artifacts/base-2/results ../artifacts/change-2/results
```

Each input may be one full BenchmarkDotNet JSON export or a directory containing
one export per case. Directory scans include nested reports but skip symbolic links.
The tool matches cases, parameters, displayed job settings,
host runtime and processor. It rejects duplicate, failed or unmatched cases.
It keeps each pair's median ns/op and bytes/op, reports median paired changes,
and counts faster pairs. Negative changes mean less time or fewer bytes.
An absent allocation measurement is not zero. Use a new output filename.

## Find candidate allocation sites in a build

```sh
dotnet build NuStreamDocs.Fonts -c Release -f net11.0
dotnet run --file benchmarks/tools/InventoryAllocationSites.cs -- ../artifacts/font-sites.json \
  NuStreamDocs.Fonts/bin/Release/net11.0/NuStreamDocs.Fonts.dll
```

Pass additional DLLs to inventory several assemblies without loading or running
them. The output lists managed method bodies, including ones with no direct
allocation instructions. Join a site by module version ID, method token and IL
offset, not by method name alone. `newarr`, `newobj` and `box` identify candidates:
a value-type constructor need not allocate, the JIT can remove allocations, and
a call can allocate inside another assembly. This inventory does not claim a
site executed or report measured bytes.

## Reuse unchanged audit results

When building the same revision in separate checkouts, map each absolute
checkout path to the same logical path. Set `audit_checkout` to the absolute
path of the checkout for that build. Run this from its `src` directory:

```sh
dotnet build NuStreamDocs.Analytics -c Release -f net11.0 \
  -p:ContinuousIntegrationBuild=true -p:PathMap="$audit_checkout=/_/audit"
```

Repeat with the same SDK, framework and build options. The symbol paths are now
logical paths, so map them back to the checkout when reading source coverage.
Reuse an earlier report only when the measured assemblies and dependencies have
the same SHA-256 hashes, and the workload inputs or test IDs match. Otherwise,
rerun the affected workloads. The path map alone does not prove a match.
