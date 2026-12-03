// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Components;

/// <summary>Turns <c>cards</c>, <c>card</c>, <c>pills</c>, <c>stats</c>, <c>timeline</c> and <c>entry</c> blocks into HTML.</summary>
[System.Diagnostics.DebuggerDisplay("ComponentsPlugin: {Name}")]
public sealed class ComponentsPlugin : IPagePreRenderPlugin, IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Output path of the stylesheet.</summary>
    private static readonly FilePath AssetFilePath = new("assets/extensions/components.css");

    /// <summary>Stylesheet bytes.</summary>
    private static readonly byte[] CssBytes = [.. ComponentsStylesheet.Css];

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "components"u8;

    /// <inheritdoc/>
    public PluginPriority PreRenderPriority => PluginPriority.Normal;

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
    bool IPagePostRenderPlugin.NeedsRewrite(ReadOnlySpan<byte> html) =>
        PageStylesheetPruner.IsUnused(html, ComponentsStylesheet.Path, "nd-card"u8)
        && PageStylesheetPruner.IsUnused(html, ComponentsStylesheet.Path, "nd-pill"u8)
        && PageStylesheetPruner.IsUnused(html, ComponentsStylesheet.Path, "nd-stat"u8)
        && PageStylesheetPruner.IsUnused(html, ComponentsStylesheet.Path, "nd-timeline"u8);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRender(in PagePostRenderContext context) =>
        PageStylesheetPruner.WriteWithoutLink(context.Html, ComponentsStylesheet.Path, context.Output);
}
