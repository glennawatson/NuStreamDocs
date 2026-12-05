// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Html;

namespace NuStreamDocs.Plugins.ExtraAssets;

/// <summary>Plugin that ships caller-supplied stylesheet and script assets, emitting matching <c>&lt;link&gt;</c> / <c>&lt;script&gt;</c> tags into every page's <c>&lt;head&gt;</c>.</summary>
[System.Diagnostics.DebuggerDisplay("ExtraAssetsPlugin: {Name}")]
public sealed class ExtraAssetsPlugin : IBuildConfigurePlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Initial capacity estimate for one stylesheet or script tag.</summary>
    private const int HeadBytesPerAsset = 80;

    /// <summary>Published output before any assets have been resolved.</summary>
    private static readonly ResolvedAssets EmptyResolvedAssets = new([], []);

    /// <summary>CSS sources accumulated through the builder API.</summary>
    private readonly List<ExtraAssetSource> _cssSources = [];

    /// <summary>JS sources accumulated through the builder API.</summary>
    private readonly List<ExtraAssetSource> _jsSources = [];

    /// <summary>The assets and head fragment from the last successful configuration.</summary>
    private ResolvedAssets _resolved = EmptyResolvedAssets;

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "extra-assets"u8;

    /// <inheritdoc/>
    /// <remarks>Publishes asset URLs before normal-band themes compose their head.</remarks>
    public PluginPriority ConfigurePriority => new(PluginBand.Early);

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [.. Volatile.Read(ref _resolved).Assets];

    /// <summary>Gets the UTF-8 leading-slash + asset directory + trailing slash for site-relative URL byte emit.</summary>
    private static ReadOnlySpan<byte> AssetDirectoryUrlPrefixUtf8 => "/assets/extra/"u8;

    /// <summary>Appends a CSS source. Called by the builder API; folds onto the existing instance when one is already registered.</summary>
    /// <param name="source">Source to add.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddCss(ExtraAssetSource source) => _cssSources.Add(source);

    /// <summary>Appends a JS source. Called by the builder API; folds onto the existing instance when one is already registered.</summary>
    /// <param name="source">Source to add.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddJs(ExtraAssetSource source) => _jsSources.Add(source);

    /// <inheritdoc/>
    public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _ = context;
        cancellationToken.ThrowIfCancellationRequested();
        if (_cssSources.Count is 0 && _jsSources.Count is 0)
        {
            return ValueTask.CompletedTask;
        }

        var assetCount = CountLocal(_cssSources) + CountLocal(_jsSources);
        (FilePath Path, byte[] Bytes)[] assets = assetCount is 0 ? [] : new (FilePath, byte[])[assetCount];
        var scriptStart = Resolve(_cssSources, assets, 0, cancellationToken);
        _ = Resolve(_jsSources, assets, scriptStart, cancellationToken);
        Volatile.Write(ref _resolved, new(assets, ComposeHead()));

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public void WriteHeadExtra(IBufferWriter<byte> writer)
    {
        var fragment = Volatile.Read(ref _resolved).Head;
        if (fragment.Length is 0)
        {
            return;
        }

        writer.Write(fragment);
    }

    /// <summary>Counts registered assets that must be shipped with the site.</summary>
    /// <param name="sources">Registered sources.</param>
    /// <returns>Count of files, embedded resources, and inline assets.</returns>
    private static int CountLocal(List<ExtraAssetSource> sources)
    {
        var count = 0;
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i].Kind is not ExtraAssetSourceKind.Url)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Resolves the bytes for every shippable source into <paramref name="assets"/>.</summary>
    /// <param name="sources">Source list.</param>
    /// <param name="assets">Output array of path and byte pairs.</param>
    /// <param name="index">Position to write the first asset.</param>
    /// <param name="cancellationToken">Cancellation for loading assets.</param>
    /// <returns>Position after the last resolved asset.</returns>
    private static int Resolve(
        List<ExtraAssetSource> sources,
        (FilePath Path, byte[] Bytes)[] assets,
        int index,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < sources.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var src = sources[i];
            if (src.Kind is ExtraAssetSourceKind.Url)
            {
                continue;
            }

            var bytes = ReadBytes(src);
            assets[index] = (new(ComposeAssetPath(src.OutputName!)), bytes);
            index++;
        }

        return index;
    }

    /// <summary>Reads the bytes for one shippable source.</summary>
    /// <param name="source">Source to resolve.</param>
    /// <returns>UTF-8 asset bytes.</returns>
    private static byte[] ReadBytes(ExtraAssetSource source) => source.Kind switch
    {
        ExtraAssetSourceKind.File => File.ReadAllBytes(source.FilePath.Value),
        ExtraAssetSourceKind.Embedded => ReadEmbedded(source),
        _ => source.InlineBytes! // Resolve skips external URLs; inline is the only remaining source kind.
    };

    /// <summary>Reads an embedded resource into a fresh byte array.</summary>
    /// <param name="source">Embedded-resource source.</param>
    /// <returns>UTF-8 asset bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] ReadEmbedded(ExtraAssetSource source) => EmbeddedResourceReader.Read(source);

    /// <summary>Writes one <c>&lt;link rel="stylesheet" href="…"&gt;</c> tag.</summary>
    /// <param name="source">CSS source.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteCssLink(ExtraAssetSource source, IBufferWriter<byte> writer)
    {
        writer.Write("<link rel=\"stylesheet\" href=\""u8);
        WriteAssetHref(source, writer);
        writer.Write("\">"u8);
    }

    /// <summary>Writes one <c>&lt;script src="…" defer&gt;</c> (or <c>type="module"</c>) tag.</summary>
    /// <param name="source">JS source.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteJsScript(ExtraAssetSource source, IBufferWriter<byte> writer)
    {
        writer.Write("<script src=\""u8);
        WriteAssetHref(source, writer);

        // ES modules are deferred by spec, so emit `type="module"` instead of `defer`.
        // Standard scripts get `defer` so they execute after the document is parsed but
        // before DOMContentLoaded — the safest default for asset registration order.
        writer.Write(source.IsModule ? "\" type=\"module\"></script>"u8 : "\" defer></script>"u8);
    }

    /// <summary>Writes the asset URL as escaped UTF-8 for an HTML attribute.</summary>
    /// <param name="source">Asset source.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteAssetHref(ExtraAssetSource source, IBufferWriter<byte> writer)
    {
        if (source.Kind is ExtraAssetSourceKind.Url)
        {
            HtmlEscape.WriteEscapedChars(source.Url.AsSpan(), writer, preserveEntities: false);
            return;
        }

        writer.Write(AssetDirectoryUrlPrefixUtf8);
        HtmlEscape.WriteEscapedChars(source.OutputName.AsSpan(), writer, preserveEntities: false);
    }

    /// <summary>Composes the asset's site-relative file path (<c>assets/extra/&lt;outputName&gt;</c>) via the project's <see cref="StringCompose"/> helper.</summary>
    /// <param name="outputName">Caller-supplied output filename (already validated non-null upstream).</param>
    /// <returns>Composed path string suitable for <see cref="FilePath"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string ComposeAssetPath(string outputName) => StringCompose.Concat("assets/extra/", outputName);

    /// <summary>Composes the head fragment: one <c>&lt;link&gt;</c> per CSS source, one <c>&lt;script&gt;</c> per JS source.</summary>
    /// <returns>UTF-8 head fragment bytes.</returns>
    private byte[] ComposeHead()
    {
        using var rental = PageBuilderPool.Rent((_cssSources.Count + _jsSources.Count) * HeadBytesPerAsset);
        var writer = rental.Writer;
        for (var i = 0; i < _cssSources.Count; i++)
        {
            WriteCssLink(_cssSources[i], writer);
        }

        for (var i = 0; i < _jsSources.Count; i++)
        {
            WriteJsScript(_jsSources[i], writer);
        }

        return [.. writer.WrittenSpan];
    }

    /// <summary>Assets and document-head content published together after configuration.</summary>
    /// <param name="assets">Files to copy to the site.</param>
    /// <param name="head">UTF-8 head content for these assets.</param>
    private sealed class ResolvedAssets((FilePath Path, byte[] Bytes)[] assets, byte[] head)
    {
        /// <summary>Gets the files to copy to the site.</summary>
        public (FilePath Path, byte[] Bytes)[] Assets { get; } = assets;

        /// <summary>Gets the UTF-8 content for the document head.</summary>
        public byte[] Head { get; } = head;
    }
}
