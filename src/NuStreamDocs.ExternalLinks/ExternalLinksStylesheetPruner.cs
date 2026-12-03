// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.ExternalLinks;

/// <summary>Removes the external links stylesheet from pages that have no processed link.</summary>
/// <remarks>
/// Links are rewritten before the theme builds the page, so the stylesheet link in the head can only be pruned after it.
/// </remarks>
[System.Diagnostics.DebuggerDisplay("ExternalLinksStylesheetPruner: {Name}")]
internal sealed class ExternalLinksStylesheetPruner : IPagePostRenderPlugin
{
    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "external-links-stylesheet"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PageStylesheetPruner.PostRenderPriority;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> html) =>
        PageStylesheetPruner.IsUnused(html, ExternalLinksStylesheet.Path, ExternalLinksStylesheet.LinkClass);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRender(in PagePostRenderContext context) =>
        PageStylesheetPruner.WriteWithoutLink(context.Html, ExternalLinksStylesheet.Path, context.Output);
}
