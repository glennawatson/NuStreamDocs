// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Fonts;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures local font discovery, metric-based stylesheets, and preload links without network access.</summary>
[DebuggerDisplay("LocalFontBenchmarks: IncludeMonospace={IncludeMonospace}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LocalFontBenchmarks
{
    /// <summary>Small synthetic WOFF2 containers carrying only head, hhea, and OS/2 metric tables.</summary>
    private static readonly (FilePath Path, ApiCompatString Data)[] MetricFiles =
    [
        ("ui-normal.woff2", "d09GMgABAAAAAABiAAMAAAAAAPYAAAAsAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAATYCJAZgG7kAAARheKtAE0owUD7ZQS522IADogAl44AWoDNALBevJ635q++3ZMTNAwA="),
        ("ui-italic.woff2", "d09GMgABAAAAAABiAAMAAAAAAPYAAAAsAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAATYCJAZgG7kAAARheKtAE0ssUD7ZQS522IADogAl44AWoDNALBevJ635q++3ZMTNAwA="),
        ("code-normal.woff2", "d09GMgABAAAAAABiAAMAAAAAAPYAAAAsAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAATYCJAZgG7kAAARheKtAE0woUD7ZQS522IADogAl44AWoDNALBevJ635q++3ZMTNAwA="),
        ("code-italic.woff2", "d09GMgABAAAAAABiAAMAAAAAAPYAAAAsAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAATYCJAZgG7kAAARheKtAE00kUD7ZQS522IADogAl44AWoDNALBevJ635q++3ZMTNAwA="),
    ];

    /// <summary>Reusable destination for the prebuilt head tags.</summary>
    private readonly ArrayBufferWriter<byte> _head = new();

    /// <summary>Plugin configured for the local fixture.</summary>
    private FontsPlugin _plugin = null!;

    /// <summary>Context locating the local font inputs.</summary>
    private BuildConfigureContext _context;

    /// <summary>Gets or sets whether to self-host a code font alongside the UI font.</summary>
    [Params(false, true)]
    public bool IncludeMonospace { get; set; }

    /// <summary>Writes the synthetic metric files and verifies CSS, copied assets, and preload links.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">Font setup did not produce its expected stylesheet and links.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        const int PrimaryFontFiles = 2;
        DirectoryPath input = new(Directory.CreateTempSubdirectory("nstd-font-bench-").FullName);
        var options = FontsOptions.Default.WithCacheDirectory(input / "cache").WithOffline(true)
            .AddLocalFont("Example UI"u8, "ui-*.woff2").WithThemeVariables("--docs-text-font"u8.ToArray());
        if (IncludeMonospace)
        {
            options = options.AddLocalFont("Example Code"u8, "code-*.woff2").WithFallback(GenericFontFamily.Monospace);
        }

        _plugin = new(options);
        _context = new(input, default, [_plugin], new());
        var expectedFiles = IncludeMonospace ? MetricFiles.Length : PrimaryFontFiles;
        for (var i = 0; i < expectedFiles; i++)
        {
            var (relativePath, data) = MetricFiles[i];
            var font = Convert.FromBase64String(data);
            if (FontMetricsReader.Read(font) is null)
            {
                throw new InvalidDataException("The synthetic WOFF2 metric fixture could not be decoded.");
            }

            await input.File(relativePath.Value).WriteAllBytesAsync(font, CancellationToken.None).ConfigureAwait(false);
        }

        await ConfigureLocalFonts().ConfigureAwait(false);
        ValidateAssets(expectedFiles);
    }

    /// <summary>Removes the benchmark-owned local font files.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _context.InputRoot.DeleteRecursive(true);

    /// <summary>Discovers the local files and prepares the content-addressed assets and CSS.</summary>
    /// <returns>A task representing the plugin's configure pass.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask ConfigureLocalFonts() => _plugin.ConfigureAsync(_context, CancellationToken.None);

    /// <summary>Copies prepared font preload and stylesheet tags into a page head.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public int WriteHeadLinks()
    {
        _head.ResetWrittenCount();
        _plugin.WriteHeadExtra(_head);
        return _head.WrittenCount;
    }

    /// <summary>Verifies the stylesheet, font files, and prepared head links.</summary>
    /// <param name="expectedFiles">Number of local font files in the chosen configuration.</param>
    /// <exception cref="InvalidDataException">The generated assets or head output did not match the fixture.</exception>
    private void ValidateAssets(int expectedFiles)
    {
        _ = WriteHeadLinks();
        var assets = _plugin.StaticAssets;
        if (assets.Length != expectedFiles + 1 || assets[^1].Path != new FilePath("assets/fonts/fonts.css"))
        {
            throw new InvalidDataException("The local font assets and stylesheet were not published.");
        }

        var css = assets[^1].Bytes.AsSpan();
        if (css.IndexOf("font-style:italic"u8) < 0 || css.IndexOf("size-adjust:"u8) < 0
            || css.IndexOf("--docs-text-font:"u8) < 0 || (css.IndexOf("Example Code"u8) >= 0) != IncludeMonospace
            || _head.WrittenSpan.IndexOf("rel=\"preload\" as=\"font\""u8) < 0
            || _head.WrittenSpan.IndexOf("href=\"/assets/fonts/fonts.css\""u8) < 0)
        {
            throw new InvalidDataException("The stylesheet or preload output did not describe the configured font families.");
        }
    }
}
