// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MarkdownExtensions.Admonitions;

/// <summary>Rewrites <c>!!! type "title"</c> blocks and GitHub <c>&gt; [!TYPE]</c> alerts into admonition HTML and ships the stylesheet.</summary>
[System.Diagnostics.DebuggerDisplay("AdmonitionPlugin: {Name}")]
public sealed class AdmonitionPlugin : IPagePreRenderPlugin, IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Stylesheet shipped with every site.</summary>
    private static readonly byte[] CssBytes =
    [
        .. """
           .admonition{border-left:4px solid var(--md-sys-color-primary,#1a73e8);
           background:var(--md-sys-color-surface-container,rgba(26,115,232,.1));
           padding:.75em 1em;margin:1em 0;border-radius:var(--md-sys-shape-corner-md,.5rem)}
           .admonition .admonition-title{font-weight:700;margin:0 0 .4em}
           .admonition.note{border-left-color:var(--md-sys-color-primary,#1a73e8)}
           .admonition.tip,.admonition.hint{border-left-color:#00bfa5;background:rgba(0,191,165,.1)}
           .admonition.important{border-left-color:#7c4dff;background:rgba(124,77,255,.1)}
           .admonition.warning,.admonition.attention{border-left-color:#ff9100;background:rgba(255,145,0,.1)}
           .admonition.danger,.admonition.caution,.admonition.error{border-left-color:var(--md-sys-color-error,#d93025);background:rgba(217,48,37,.1)}
           .admonition.info,.admonition.todo{border-left-color:#00b8d4;background:rgba(0,184,212,.1)}
           .admonition.success,.admonition.check{border-left-color:#00c853;background:rgba(0,200,83,.1)}
           .admonition.quote,.admonition.cite{border-left-color:var(--md-sys-color-outline,#9e9e9e);
           background:var(--md-sys-color-surface-container-low,rgba(158,158,158,.1))}
           """u8
    ];

    /// <summary>Relative path for the css asset.</summary>
    private static readonly FilePath AssetFilePath = new("assets/extensions/admonition.css");

    /// <summary>Configured admonition options.</summary>
    private readonly AdmonitionOptions _options;

    /// <summary>Initializes a new instance of the <see cref="AdmonitionPlugin"/> class with default options.</summary>
    public AdmonitionPlugin()
        : this(AdmonitionOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AdmonitionPlugin"/> class.</summary>
    /// <param name="options">Admonition options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is <c>null</c>.</exception>
    public AdmonitionPlugin(AdmonitionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "admonitions"u8;

    /// <inheritdoc/>
    public PluginPriority PreRenderPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [(AssetFilePath, CssBytes)];

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PageStylesheetPruner.PostRenderPriority;

    /// <summary>Gets the path the stylesheet link's <c>href</c> ends with.</summary>
    private static ReadOnlySpan<byte> StylesheetPath => "assets/extensions/admonition.css"u8;

    /// <summary>Gets the markup an admonition writes into the page body.</summary>
    private static ReadOnlySpan<byte> BodyMarker => "admonition"u8;

    /// <summary>Gets the stylesheet link injected on every page.</summary>
    private static ReadOnlySpan<byte> LinkBytes => """<link rel="stylesheet" href="/assets/extensions/admonition.css">"""u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> source) =>
        MarkdownMarkerProbes.HasAdmonitionOpener(source)
        || (_options.GitHubAlerts && MarkdownMarkerProbes.HasGitHubAlertOpener(source));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PreRender(in PagePreRenderContext context) =>
        AdmonitionRewriter.Rewrite(context.Source, _options.GitHubAlerts, context.Output);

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
