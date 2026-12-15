// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MarkdownExtensions.Details;

/// <summary>Collapsible-details plugin — rewrites <c>???</c> (collapsed) and <c>???+</c> (open) blocks into <c>&lt;details&gt;</c> elements.</summary>
[System.Diagnostics.DebuggerDisplay("DetailsPlugin: {Name}")]
public sealed class DetailsPlugin : IPagePreRenderPlugin, IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Stylesheet shipped with every site.</summary>
    private static readonly byte[] CssBytes =
    [
        .. """
           details{border-left:4px solid var(--md-sys-color-primary,#1a73e8);
           background:var(--md-sys-color-surface-container-low,rgba(26,115,232,.06));
           padding:.65em 1em;margin:1em 0;border-radius:var(--md-sys-shape-corner-md,.5rem)}
           details>summary{font-weight:700;cursor:pointer;list-style:none}
           details>summary::-webkit-details-marker{display:none}
           details>summary::before{content:"\25B8";display:inline-block;margin-right:.4em;transition:transform .15s ease}
           details[open]>summary::before{transform:rotate(90deg)}
           details.tip,details.hint{border-left-color:#00bfa5;background:rgba(0,191,165,.06)}
           details.warning,details.caution,details.attention{border-left-color:#ff9100;background:rgba(255,145,0,.06)}
           details.danger,details.error{border-left-color:var(--md-sys-color-error,#d93025);background:rgba(217,48,37,.08)}
           details.info,details.todo{border-left-color:#00b8d4;background:rgba(0,184,212,.06)}
           details.success,details.check{border-left-color:#00c853;background:rgba(0,200,83,.06)}
           details.quote,details.cite{border-left-color:var(--md-sys-color-outline,#9e9e9e);
           background:var(--md-sys-color-surface-container-low,rgba(158,158,158,.08))}
           """u8
    ];

    /// <summary>Relative path for the css asset.</summary>
    private static readonly FilePath AssetFilePath = new("assets/extensions/details.css");

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "details"u8;

    /// <inheritdoc/>
    public PluginPriority PreRenderPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [(AssetFilePath, CssBytes)];

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PageStylesheetPruner.PostRenderPriority;

    /// <summary>Gets the path the stylesheet link's <c>href</c> ends with.</summary>
    private static ReadOnlySpan<byte> StylesheetPath => "assets/extensions/details.css"u8;

    /// <summary>Gets the markup a collapsible block writes into the page body.</summary>
    private static ReadOnlySpan<byte> BodyMarker => "<details"u8;

    /// <summary>Gets the stylesheet link injected on every page.</summary>
    private static ReadOnlySpan<byte> LinkBytes => """<link rel="stylesheet" href="/assets/extensions/details.css">"""u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> source) =>
        MarkdownMarkerProbes.HasDetailsOpener(source);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PreRender(in PagePreRenderContext context) =>
        DetailsRewriter.Rewrite(context.Source, context.Output);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(LinkBytes);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool IPagePostRenderPlugin.NeedsRewrite(ReadOnlySpan<byte> html) =>
        PageStylesheetPruner.IsUnused(html, StylesheetPath, BodyMarker);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRender(in PagePostRenderContext context) =>
        PageStylesheetPruner.WriteWithoutLink(context.Html, StylesheetPath, context.Output);
}
