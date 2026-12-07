// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Links;

/// <summary>
/// Post-render plugin that rewrites <c>&lt;a href="…/foo.md"&gt;</c> hrefs into the rendered
/// <c>.html</c> (or <c>foo/</c> directory-URL) form. External URLs and non-Markdown hrefs pass
/// through unchanged.
/// </summary>
/// <param name="useDirectoryUrls">Directory URL override, or null to use the build configuration.</param>
[System.Diagnostics.DebuggerDisplay("MarkdownLinkRewriterPlugin: {Name}")]
public sealed class MarkdownLinkRewriterPlugin(bool? useDirectoryUrls) : IBuildConfigurePlugin, IPagePostRenderPlugin
{
    /// <summary>Caller-supplied directory-URL override; null defers to the config.</summary>
    private readonly bool? _useDirectoryUrlsOverride = useDirectoryUrls;

    /// <summary>Resolved directory-URL toggle captured during <see cref="ConfigureAsync"/>.</summary>
    private bool _useDirectoryUrls;

    /// <summary>Initializes a new instance of the <see cref="MarkdownLinkRewriterPlugin"/> class with no caller override (config-driven).</summary>
    public MarkdownLinkRewriterPlugin()
        : this(null)
    {
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "markdown-link-rewriter"u8;

    /// <inheritdoc/>
    public PluginPriority ConfigurePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _useDirectoryUrls = _useDirectoryUrlsOverride ?? context.UseDirectoryUrls;
        _ = cancellationToken;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => MarkdownLinkRewriter.NeedsRewrite(html);

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var prependParent = _useDirectoryUrls && IsNonIndexMarkdownPath(context.RelativePath);
        MarkdownLinkRewriter.RewriteInto(context.Html, _useDirectoryUrls, prependParent, context.Output);
    }

    /// <summary>Returns true when <paramref name="relativePath"/> names a non-index markdown file (gains an extra directory level under directory-URL mode).</summary>
    /// <param name="relativePath">Source-relative page path.</param>
    /// <returns>True for non-index markdown pages.</returns>
    private static bool IsNonIndexMarkdownPath(in FilePath relativePath)
    {
        if (!relativePath.AsSpan().EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var name = Path.GetFileNameWithoutExtension(relativePath.Value.AsSpan());
        return !name.Equals("index", StringComparison.OrdinalIgnoreCase);
    }
}
