// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Announcement;

/// <summary>Adds an announcement bar at the very top of every page, with a per-page <c>banner:</c> frontmatter override.</summary>
/// <remarks>
/// Runs as a post-render plugin right after the theme, not as a post-resolve plugin. Post-render still sees the whole
/// themed page and also receives the page's Markdown source, which carries the frontmatter that post-resolve never sees.
/// It runs before the CSP plugin, so the inline script that remembers a dismissal gets hashed into the policy.
/// </remarks>
[System.Diagnostics.DebuggerDisplay("AnnouncementPlugin: {Name}")]
public sealed class AnnouncementPlugin : IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Tiebreak that places this plugin after the theme and the stylesheet pruners but before the CSP plugin.</summary>
    private const int AfterThemeBeforeCspTiebreak = 20;

    /// <summary>Output path of the stylesheet.</summary>
    private static readonly FilePath AssetFilePath = new("assets/extensions/announcement.css");

    /// <summary>Stylesheet bytes.</summary>
    private static readonly byte[] CssBytes = [.. AnnouncementStylesheet.Css];

    /// <summary>The site-wide bar, or empty when the site has none.</summary>
    private readonly byte[] _siteBar;

    /// <summary>Initializes a new instance of the <see cref="AnnouncementPlugin"/> class with no site-wide bar.</summary>
    public AnnouncementPlugin()
        : this(AnnouncementOptions.PageOnly)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AnnouncementPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    /// <exception cref="ArgumentException">Thrown when a dismissible site-wide bar has no id.</exception>
    public AnnouncementPlugin(AnnouncementOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Content is not [_, ..])
        {
            _siteBar = [];
            return;
        }

        if (options.Dismissible && options.Id is not [_, ..])
        {
            throw new ArgumentException("A dismissible announcement needs an id to remember the dismissal under.", nameof(options));
        }

        ArrayBufferWriter<byte> bar = new();
        AnnouncementBar.Write(bar, options.Content, options.Id, options.Dismissible);
        _siteBar = [.. bar.WrittenSpan];
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "announcement"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Latest, AfterThemeBeforeCspTiebreak);

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [(AssetFilePath, CssBytes)];

    /// <summary>Gets the stylesheet link written into every page head.</summary>
    private static ReadOnlySpan<byte> LinkBytes => """<link rel="stylesheet" href="/assets/extensions/announcement.css">"""u8;

    /// <summary>Gets the frontmatter key that overrides the bar for one page.</summary>
    private static ReadOnlySpan<byte> BannerKey => "banner"u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(LinkBytes);

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> html) =>
        html.IndexOf("<body"u8) >= 0 || AnnouncementBar.FindBodyContentStart(html) >= 0;

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var html = context.Html;
        var insertAt = AnnouncementBar.FindBodyContentStart(html);
        var banner = FrontmatterValueExtractor.GetScalar(context.Source, BannerKey);
        var hidden = AsciiByteHelpers.EqualsIgnoreAsciiCase(banner, "false"u8);
        var pageText = YamlByteScanner.Unquote(banner);
        var hasPageBar = !hidden && pageText is [_, ..];
        if (insertAt < 0 || hidden || (!hasPageBar && _siteBar.Length is 0))
        {
            // No bar on this page, so its stylesheet link would only be a wasted request.
            PageStylesheetPruner.WriteWithoutLink(html, AnnouncementStylesheet.Path, context.Output);
            return;
        }

        context.Output.Write(html[..insertAt]);
        context.Output.Write("\n"u8);
        if (hasPageBar)
        {
            // A page banner is a one-off notice, so it is never dismissible and never touches localStorage.
            AnnouncementBar.Write(context.Output, pageText, [], false);
        }
        else
        {
            context.Output.Write(_siteBar);
        }

        context.Output.Write(html[insertAt..]);
    }
}
