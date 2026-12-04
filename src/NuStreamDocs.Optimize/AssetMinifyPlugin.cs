// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Optimize.Logging;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Optimize;

/// <summary>Minifies every <c>.css</c> and <c>.js</c> file in the output, in place, before any compression pass.</summary>
/// <param name="logger">Logger for the summary line.</param>
/// <remarks>Files named <c>*.min.css</c> or <c>*.min.js</c> are already minified and are skipped.</remarks>
[System.Diagnostics.DebuggerDisplay("AssetMinifyPlugin: {Name}")]
public sealed class AssetMinifyPlugin(ILogger logger) : IBuildFinalizePlugin
{
    /// <summary>Gets the logger.</summary>
    private readonly ILogger _logger = logger;

    /// <summary>Initializes a new instance of the <see cref="AssetMinifyPlugin"/> class without logging.</summary>
    public AssetMinifyPlugin()
        : this(NullLogger.Instance)
    {
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "asset-minify"u8;

    /// <inheritdoc/>
    /// <remarks>Runs before <see cref="OptimizePlugin"/> so the compressed copies hold the minified bytes.</remarks>
    public PluginPriority FinalizePriority => new(PluginBand.Latest);

    /// <inheritdoc/>
    public async ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(context.OutputRoot))
        {
            return;
        }

        var files = 0;
        long saved = 0;
        foreach (var path in Directory.EnumerateFiles(context.OutputRoot.Value, "*.*", SearchOption.AllDirectories))
        {
            var removed = await MinifyFileAsync((FilePath)path, cancellationToken).ConfigureAwait(false);
            if (removed <= 0)
            {
                continue;
            }

            files++;
            saved += removed;
        }

        OptimizeLoggingHelper.LogAssetMinifyComplete(_logger, files, saved);
    }

    /// <summary>Minifies one file when it is an unminified stylesheet or script.</summary>
    /// <param name="path">File path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bytes removed, or 0 when the file was left as it is.</returns>
    internal static async Task<long> MinifyFileAsync(FilePath path, CancellationToken cancellationToken)
    {
        var kind = KindOf(path);
        if (kind is AssetKind.None)
        {
            return 0;
        }

        var source = await File.ReadAllBytesAsync(path.Value, cancellationToken).ConfigureAwait(false);
        if (source.Length is 0)
        {
            return 0;
        }

        var output = new ArrayBufferWriter<byte>(source.Length);
        if (!TryMinify(kind, source, output) || output.WrittenCount >= source.Length)
        {
            return 0;
        }

        await File.WriteAllBytesAsync(path.Value, output.WrittenMemory, cancellationToken).ConfigureAwait(false);
        return source.Length - output.WrittenCount;
    }

    /// <summary>Runs the minifier for <paramref name="kind"/>.</summary>
    /// <param name="kind">Asset kind.</param>
    /// <param name="source">File bytes.</param>
    /// <param name="output">Destination.</param>
    /// <returns>True when <paramref name="output"/> holds a minified copy.</returns>
    private static bool TryMinify(AssetKind kind, ReadOnlySpan<byte> source, ArrayBufferWriter<byte> output)
    {
        if (kind is AssetKind.Script)
        {
            return JsLineMinifier.TryMinify(source, output);
        }

        CssMinifier.Minify(source, output);
        return true;
    }

    /// <summary>Classifies <paramref name="path"/> by its file name.</summary>
    /// <param name="path">File path.</param>
    /// <returns>The asset kind, or <see cref="AssetKind.None"/> for other and already-minified files.</returns>
    private static AssetKind KindOf(FilePath path)
    {
        var name = path.FileName;
        if (name.EndsWith(".min.css", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase))
        {
            return AssetKind.None;
        }

        if (name.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
        {
            return AssetKind.Stylesheet;
        }

        return name.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ? AssetKind.Script : AssetKind.None;
    }
}
