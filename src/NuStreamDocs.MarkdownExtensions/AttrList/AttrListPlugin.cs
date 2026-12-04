// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MarkdownExtensions.AttrList;

/// <summary>
/// Block attr-list plugin — lifts a trailing <c>{: #id .class key=value}</c> token into HTML
/// attributes on the enclosing block element. Also supports inline <c>[text]{ attributes }</c>
/// spans. Covers <c>h1-h6</c>, <c>p</c>, <c>li</c>,
/// <c>td</c>, <c>th</c>, <c>dd</c>, <c>dt</c>, <c>blockquote</c>.
/// </summary>
[System.Diagnostics.DebuggerDisplay("AttrListPlugin: {Name}")]
public sealed class AttrListPlugin : IPagePostRenderPlugin, IPagePreRenderPlugin
{
    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "attr-list"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => AttrListRewriter.NeedsRewrite(html);

    /// <inheritdoc/>
    PluginPriority IPagePreRenderPlugin.PreRenderPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool IPagePreRenderPlugin.NeedsRewrite(ReadOnlySpan<byte> source) => SpanAttrListRewriter.NeedsRewrite(source);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void IPagePreRenderPlugin.PreRender(in PagePreRenderContext context) =>
        SpanAttrListRewriter.Rewrite(context.Source, context.Output);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRender(in PagePostRenderContext context) =>
        AttrListRewriter.RewriteInto(context.Html, context.Output);
}
