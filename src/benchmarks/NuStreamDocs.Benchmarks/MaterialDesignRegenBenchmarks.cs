// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using RegenCommand = NuStreamDocs.Icons.MaterialDesign.Regen.Program;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the icon catalog command against a local SVG checkout.</summary>
[DebuggerDisplay("Icon regeneration: {Icons} icons")]
[ShortRunJob]
[MemoryDiagnoser]
public class MaterialDesignRegenBenchmarks
{
    /// <summary>Small set for validating the command path.</summary>
    private const int SmallIconCount = 25;

    /// <summary>Larger set for exercising file reads and catalog generation.</summary>
    private const int LargeIconCount = 300;

    /// <summary>Single-path SVG payload reused for every local icon.</summary>
    private static readonly ReadOnlyMemory<byte> Svg = "<svg><path d=\"M1 1h22v22H1z\"/></svg>"u8.ToArray();

    /// <summary>Managed stand-in for the upstream checkout.</summary>
    private Func<ProcessStartInfo, CancellationToken, Task>? _prepareCheckout;

    /// <summary>Output workspace for this benchmark case.</summary>
    private DirectoryPath _workspace;

    /// <summary>Expected catalog file.</summary>
    private FilePath _catalog;

    /// <summary>Names of the local SVG entries.</summary>
    private ApiCompatString[] _names = [];

    /// <summary>Command arguments for writing the catalog.</summary>
    private string[] _arguments = [];

    /// <summary>Gets or sets the number of icons in the checkout.</summary>
    [Params(SmallIconCount, LargeIconCount)]
    public int Icons { get; set; }

    /// <summary>Prepares the input names and validates that the command can generate a catalog.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidOperationException">The local generation run failed or omitted the fixture icon data.</exception>
    [GlobalSetup]
    public async Task GlobalSetup()
    {
        _workspace = Directory.CreateTempSubdirectory("nustreamdocs-mdi-benchmark-").FullName;
        _catalog = _workspace.File("IconCatalog.g.cs");
        _arguments = ["--output", _catalog];
        _prepareCheckout = PrepareCheckoutAsync;
        _names = new ApiCompatString[Icons];
        for (var i = 0; i < _names.Length; i++)
        {
            _names[i] = $"icon-{i.ToString(CultureInfo.InvariantCulture)}.svg";
        }

        try
        {
            if (await RegenerateCatalog().ConfigureAwait(false) != 0)
            {
                throw new InvalidOperationException("The icon command did not generate a catalog for the local fixture.");
            }

            var catalog = await File.ReadAllTextAsync(_catalog, CancellationToken.None).ConfigureAwait(false);
            var lastIcon = $"icon-{(Icons - 1).ToString(CultureInfo.InvariantCulture)}";
            if (!catalog.Contains(lastIcon, StringComparison.Ordinal) || !catalog.Contains("M1 1h22v22H1z", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The generated catalog does not contain the expected local icons.");
            }
        }
        catch
        {
            GlobalCleanup();
            throw;
        }
    }

    /// <summary>Removes the generated catalog.</summary>
    [GlobalCleanup]
    public void GlobalCleanup()
    {
        if (Directory.Exists(_workspace))
        {
            Directory.Delete(_workspace, recursive: true);
        }
    }

    /// <summary>Populates a local checkout and builds the catalog, without calling Git or the network.</summary>
    /// <returns>The command exit code.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<int> RegenerateCatalog() =>
        RegenCommand.RunAsync(_arguments, _workspace, TextWriter.Null, TextWriter.Null, _prepareCheckout!, CancellationToken.None);

    /// <summary>Writes a set of single-path SVGs to the requested checkout directory.</summary>
    /// <param name="clone">The command that would normally clone the repository.</param>
    /// <param name="cancellationToken">Cancellation for writes to the checkout.</param>
    /// <returns>A task representing fixture creation.</returns>
    private async Task PrepareCheckoutAsync(ProcessStartInfo clone, CancellationToken cancellationToken)
    {
        DirectoryPath checkout = clone.ArgumentList[^1];
        var svgRoot = checkout / "svg";
        _ = svgRoot.Create();
        for (var i = 0; i < _names.Length; i++)
        {
            await File.WriteAllBytesAsync(svgRoot.File(_names[i]), Svg, cancellationToken).ConfigureAwait(false);
        }
    }
}
