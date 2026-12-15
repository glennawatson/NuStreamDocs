// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using NuStreamDocs.Common;
using NuStreamDocs.Html;

namespace NuStreamDocs.Plugins.ExtraAssets;

/// <summary>Plugin that ships caller-supplied stylesheet and script assets, emitting matching <c>&lt;link&gt;</c> / <c>&lt;script&gt;</c> tags into every page's <c>&lt;head&gt;</c>.</summary>
[System.Diagnostics.DebuggerDisplay("ExtraAssetsPlugin: {Name}")]
public sealed class ExtraAssetsPlugin : IBuildConfigurePlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Initial capacity estimate for one stylesheet or script tag.</summary>
    private const int HeadBytesPerAsset = 96;

    /// <summary>Number of leading SHA-256 digest bytes formatted into the <c>?v=</c> cache-busting query token.</summary>
    private const int VersionHashByteCount = 4;

    /// <summary>Number of lowercase hex digits emitted for the cache-busting query token.</summary>
    private const int VersionHashHexLength = 8;

    /// <summary>Bit shift extracting the upper nibble of one digest byte.</summary>
    private const int UpperNibbleShift = 4;

    /// <summary>Bit mask extracting the lower nibble of one digest byte.</summary>
    private const int LowerNibbleMask = 0x0F;

    /// <summary>Hex digits per byte.</summary>
    private const int HexCharsPerByte = 2;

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

    /// <summary>Gets lowercase ASCII hexadecimal digits for cache-busting token formatting.</summary>
    private static ReadOnlySpan<byte> LowerHexDigitsUtf8 => "0123456789abcdef"u8;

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
        Volatile.Write(ref _resolved, new(assets, ComposeHead(assets)));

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
            assets[index] = (ComposeAssetPath(src.OutputName!), bytes);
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
    /// <param name="assetBytes">Resolved UTF-8 asset bytes for local assets; empty for external URLs.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteCssLink(ExtraAssetSource source, ReadOnlySpan<byte> assetBytes, IBufferWriter<byte> writer)
    {
        writer.Write("<link rel=\"stylesheet\" href=\""u8);
        WriteAssetHref(source, assetBytes, writer);
        writer.Write("\">"u8);
    }

    /// <summary>Writes one <c>&lt;script src="…" defer&gt;</c> (or <c>type="module"</c>) tag.</summary>
    /// <param name="source">JS source.</param>
    /// <param name="assetBytes">Resolved UTF-8 asset bytes for local assets; empty for external URLs.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteJsScript(ExtraAssetSource source, ReadOnlySpan<byte> assetBytes, IBufferWriter<byte> writer)
    {
        writer.Write("<script src=\""u8);
        WriteAssetHref(source, assetBytes, writer);

        // ES modules are deferred by spec, so emit `type="module"` instead of `defer`.
        // Standard scripts get `defer` so they execute after the document is parsed but
        // before DOMContentLoaded — the safest default for asset registration order.
        writer.Write(source.IsModule ? "\" type=\"module\"></script>"u8 : "\" defer></script>"u8);
    }

    /// <summary>Writes the asset URL as escaped UTF-8 for an HTML attribute, appending a deterministic content-hash query to shipped assets.</summary>
    /// <param name="source">Asset source.</param>
    /// <param name="assetBytes">Resolved UTF-8 asset bytes for local assets; empty for external URLs.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteAssetHref(ExtraAssetSource source, ReadOnlySpan<byte> assetBytes, IBufferWriter<byte> writer)
    {
        if (source.Kind is ExtraAssetSourceKind.Url)
        {
            HtmlEscape.WriteEscapedChars(source.Url.AsSpan(), writer, preserveEntities: false);
            return;
        }

        writer.Write(AssetDirectoryUrlPrefixUtf8);
        HtmlEscape.WriteEscapedChars(source.OutputName.AsSpan(), writer, preserveEntities: false);
        WriteContentHashQuery(assetBytes, writer);
    }

    /// <summary>Writes <c>?v=&lt;8-hex-sha256&gt;</c> computed from <paramref name="assetBytes"/> directly as UTF-8.</summary>
    /// <param name="assetBytes">Resolved UTF-8 asset bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteContentHashQuery(ReadOnlySpan<byte> assetBytes, IBufferWriter<byte> writer)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        _ = SHA256.HashData(assetBytes, digest);
        writer.Write("?v="u8);
        var destination = writer.GetSpan(VersionHashHexLength);
        var digits = LowerHexDigitsUtf8;
        for (var i = 0; i < VersionHashByteCount; i++)
        {
            var value = digest[i];
            var offset = i * HexCharsPerByte;
            destination[offset] = digits[value >> UpperNibbleShift];
            destination[offset + 1] = digits[value & LowerNibbleMask];
        }

        writer.Advance(VersionHashHexLength);
    }

    /// <summary>Composes the asset's site-relative file path (<c>assets/extra/&lt;outputName&gt;</c>).</summary>
    /// <param name="outputName">Caller-supplied output filename.</param>
    /// <returns>Site-relative output file path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FilePath ComposeAssetPath(in FilePath outputName) =>
        new(StringCompose.Concat("assets/extra/", outputName.Value));

    /// <summary>Returns the next resolved local asset payload, or an empty span for external URLs.</summary>
    /// <param name="source">Current asset source.</param>
    /// <param name="assets">Resolved local assets.</param>
    /// <param name="assetIndex">Cursor into <paramref name="assets"/>.</param>
    /// <returns>Asset bytes for local assets; empty for external URLs.</returns>
    private static ReadOnlySpan<byte> NextLocalAssetBytes(
        ExtraAssetSource source,
        (FilePath Path, byte[] Bytes)[] assets,
        ref int assetIndex)
    {
        if (source.Kind is ExtraAssetSourceKind.Url)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        var bytes = assets[assetIndex].Bytes;
        assetIndex++;
        return bytes;
    }

    /// <summary>Composes the head fragment: one <c>&lt;link&gt;</c> per CSS source, one <c>&lt;script&gt;</c> per JS source.</summary>
    /// <param name="assets">Resolved local assets in CSS-then-JS registration order.</param>
    /// <returns>UTF-8 head fragment bytes.</returns>
    private byte[] ComposeHead((FilePath Path, byte[] Bytes)[] assets)
    {
        using var rental = PageBuilderPool.Rent((_cssSources.Count + _jsSources.Count) * HeadBytesPerAsset);
        var writer = rental.Writer;
        var assetIndex = 0;
        for (var i = 0; i < _cssSources.Count; i++)
        {
            var source = _cssSources[i];
            WriteCssLink(source, NextLocalAssetBytes(source, assets, ref assetIndex), writer);
        }

        for (var i = 0; i < _jsSources.Count; i++)
        {
            var source = _jsSources[i];
            WriteJsScript(source, NextLocalAssetBytes(source, assets, ref assetIndex), writer);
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
