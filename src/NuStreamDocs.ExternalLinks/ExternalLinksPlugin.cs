// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.ExternalLinks;

/// <summary>Opens links to other sites in a new tab with safe <c>rel</c> values, a hidden screen reader label and an optional icon.</summary>
[System.Diagnostics.DebuggerDisplay("ExternalLinksPlugin: {Name}")]
public sealed class ExternalLinksPlugin : IBuildConfigurePlugin, IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Output path of the stylesheet.</summary>
    private static readonly FilePath StylesheetFilePath = new("assets/stylesheets/nstd-external-links.css");

    /// <summary>Configured options.</summary>
    private readonly ExternalLinksOptions _options;

    /// <summary>Lowercase host of the configured site URL; empty when none is configured.</summary>
    private byte[] _siteHost = [];

    /// <summary>Initializes a new instance of the <see cref="ExternalLinksPlugin"/> class with default options.</summary>
    public ExternalLinksPlugin()
        : this(ExternalLinksOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ExternalLinksPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public ExternalLinksPlugin(ExternalLinksOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "external-links"u8;

    /// <inheritdoc/>
    public PluginPriority ConfigurePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Late);

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [(StylesheetFilePath, [.. ExternalLinksStylesheet.Css])];

    /// <inheritdoc/>
    public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        _siteHost = ExternalLinkHost.TryGetHost(context.SiteUrl, out var host)
            ? AsciiByteHelpers.ToLowerCaseInvariant(host)
            : [];
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public void WriteHeadExtra(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write("<link rel=\"stylesheet\" href=\"/"u8);
        writer.Write(ExternalLinksStylesheet.Path);
        writer.Write("\">\n"u8);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => ExternalLinkRewriter.MayContainExternalLinks(html);

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        if (!ExternalLinkRewriter.RewriteInto(context.Html, _options, _siteHost, context.Output))
        {
            context.Output.Write(context.Html);
        }
    }
}
