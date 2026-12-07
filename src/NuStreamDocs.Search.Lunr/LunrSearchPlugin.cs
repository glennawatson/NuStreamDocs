// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Search.Lunr;

/// <summary>Lunr-format search-index plugin.</summary>
[System.Diagnostics.DebuggerDisplay("LunrSearchPlugin: {StaticAssets}")]
public sealed class LunrSearchPlugin : SearchPluginBase, IStaticAssetProvider
{
    /// <summary>Output path of the vendored Lunr runtime.</summary>
    private static readonly FilePath LunrRuntimePath = new("assets/javascripts/lunr.min.js");

    /// <summary>Output path of the bind glue script.</summary>
    private static readonly FilePath BindScriptPath = new("assets/javascripts/lunr-bind.js");

    /// <summary>Cached bind-script bytes.</summary>
    private static readonly byte[] BindScriptBytes = LunrBindScript.Bytes.ToArray();

    /// <summary>Cached static-asset array surfaced via <see cref="IStaticAssetProvider"/>.</summary>
    private static readonly (FilePath Path, byte[] Bytes)[] StaticAssetSet =
    [
        (LunrRuntimePath, LunrAssets.LunrMinJsBytes()),
        (BindScriptPath, BindScriptBytes)
    ];

    /// <summary>Captured option set.</summary>
    private readonly LunrOptions _options;

    /// <summary>Initializes a new instance of the <see cref="LunrSearchPlugin"/> class with default options.</summary>
    public LunrSearchPlugin()
        : this(LunrOptions.Default, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LunrSearchPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public LunrSearchPlugin(in LunrOptions options)
        : this(options, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LunrSearchPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="logger">Logger for diagnostics.</param>
    public LunrSearchPlugin(in LunrOptions options, ILogger logger)
        : base(new LunrEngine(options.Language, options.ExtraStopwords), logger) =>
        _options = options;

    /// <summary>Gets the pinned upstream Lunr.js version of the vendored bundle this plugin ships.</summary>
    public static string PinnedRuntimeVersion => LunrAssets.PinnedVersion;

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => StaticAssetSet;

    /// <inheritdoc/>
    protected override PathSegment OutputSubdirectory => _options.OutputSubdirectory;

    /// <inheritdoc/>
    protected override int MinTokenLength => _options.MinTokenLength;

    /// <inheritdoc/>
    protected override byte[][] SearchableFrontmatterKeys => _options.SearchableFrontmatterKeys;

    /// <inheritdoc/>
    protected override byte[] SectionPriorities => _options.SectionPriorities;

    /// <summary>Gets the script tags that load the Lunr runtime and search bindings.</summary>
    private static ReadOnlySpan<byte> HeadExtraBytes => """
           <script src="/assets/javascripts/lunr.min.js" defer></script>
           <script src="/assets/javascripts/lunr-bind.js" data-search-root="../../" defer></script>
           """u8;

    /// <summary>Writes compression sidecars when the index is present and compression is enabled.</summary>
    /// <param name="primary">The index path, or an empty path when no index was written.</param>
    /// <param name="compression">The sidecar formats to emit.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes after writing the requested sidecars.</returns>
    internal static async ValueTask WriteCompressionSidecarsAsync(FilePath primary, SearchCompression compression, CancellationToken cancellationToken)
    {
        if (compression is SearchCompression.None || primary.IsEmpty || !primary.Exists())
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        await using var input = new FileStream(
            primary.Value,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 0,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await WriteGzipAsync(StringCompose.Concat(primary.Value, ".gz"), input, cancellationToken).ConfigureAwait(false);
        if (compression is not SearchCompression.Smallest)
        {
            return;
        }

        input.Position = 0;
        await WriteBrotliAsync(StringCompose.Concat(primary.Value, ".br"), input, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override ValueTask OnIndexWrittenAsync(DirectoryPath siteRoot, CancellationToken cancellationToken) =>
        WriteCompressionSidecarsAsync(PrimaryIndexPath, _options.Compression, cancellationToken);

    /// <inheritdoc/>
    protected override void WriteEngineHeadExtra(IBufferWriter<byte> writer) => writer.Write(HeadExtraBytes);

    /// <summary>Writes the index as a gzip file.</summary>
    /// <param name="path">Absolute output path.</param>
    /// <param name="input">Index stream positioned at the start.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file has been written.</returns>
    private static async Task WriteGzipAsync(FilePath path, FileStream input, CancellationToken cancellationToken)
    {
        await using var output = File.Create(path.Value);
        await using GZipStream gzip = new(output, CompressionLevel.SmallestSize, false);
        await input.CopyToAsync(gzip, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the index as a Brotli file.</summary>
    /// <param name="path">Absolute output path.</param>
    /// <param name="input">Index stream positioned at the start.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file has been written.</returns>
    private static async Task WriteBrotliAsync(FilePath path, FileStream input, CancellationToken cancellationToken)
    {
        await using var output = File.Create(path.Value);
        await using BrotliStream brotli = new(output, CompressionLevel.SmallestSize, false);
        await input.CopyToAsync(brotli, cancellationToken).ConfigureAwait(false);
    }
}
