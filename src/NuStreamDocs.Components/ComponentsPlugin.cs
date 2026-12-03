// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Components;

/// <summary>Turns <c>cards</c>, <c>card</c>, <c>pills</c>, <c>stats</c>, <c>timeline</c>, <c>entry</c>, <c>hero</c>, <c>buttons</c> and <c>quote</c> blocks into HTML.</summary>
[System.Diagnostics.DebuggerDisplay("ComponentsPlugin: {Name}")]
public sealed class ComponentsPlugin : IPagePreRenderPlugin, IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Tiebreak within the early band that places this plugin after snippet includes.</summary>
    private const int AfterSnippetsTiebreak = 10;

    /// <summary>Output path of the stylesheet.</summary>
    private static readonly FilePath AssetFilePath = new("assets/extensions/components.css");

    /// <summary>Stylesheet bytes.</summary>
    private static readonly byte[] CssBytes = [.. ComponentsStylesheet.Css];

    /// <summary>Class names whose presence in a page body means the page uses a component.</summary>
    private static readonly byte[][] BodyMarkers =
    [
        [.. "nd-card"u8],
        [.. "nd-pill"u8],
        [.. "nd-stat"u8],
        [.. "nd-timeline"u8],
        [.. "nd-hero"u8],
        [.. "nd-button"u8],
        [.. "nd-quote"u8],
        [.. "nd-steps"u8],
        [.. "nd-gallery"u8],
        [.. "nd-specs"u8],
        [.. "nd-file-tree"u8],
        [.. "nd-verdict"u8],
    ];

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "components"u8;

    /// <inheritdoc/>
    /// <remarks>
    /// Runs in the early band, after snippet includes, so icon, emoji and other inline plugins see a component's
    /// shortcodes after this plugin has written its HTML. Running after them would escape the HTML they produce.
    /// </remarks>
    public PluginPriority PreRenderPriority => new(PluginBand.Early, AfterSnippetsTiebreak);

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PageStylesheetPruner.PostRenderPriority;

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [(AssetFilePath, CssBytes)];

    /// <summary>Gets the stylesheet link written into every page head.</summary>
    private static ReadOnlySpan<byte> LinkBytes => """<link rel="stylesheet" href="/assets/extensions/components.css">"""u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> source) => ComponentBlockScanner.MayContainBlocks(source);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PreRender(in PagePreRenderContext context) => ComponentRewriter.Rewrite(context.Source, context.Output);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(LinkBytes);

    /// <inheritdoc/>
    bool IPagePostRenderPlugin.NeedsRewrite(ReadOnlySpan<byte> html)
    {
        var markers = BodyMarkers;
        for (var i = 0; i < markers.Length; i++)
        {
            if (!PageStylesheetPruner.IsUnused(html, ComponentsStylesheet.Path, markers[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRender(in PagePostRenderContext context) =>
        PageStylesheetPruner.WriteWithoutLink(context.Html, ComponentsStylesheet.Path, context.Output);
}
