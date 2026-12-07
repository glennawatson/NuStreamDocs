// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Blog;

/// <summary>
/// Plugin that scans a Wyam-style flat blog directory and registers the
/// generated index plus tag archives as synthetic pages on the build context
/// before page discovery — nothing lands on disk in the source tree.
/// </summary>
/// <param name="options">Blog generation options.</param>
/// <param name="logger">Receives blog generation diagnostics.</param>
[System.Diagnostics.DebuggerDisplay("WyamBlogPlugin: {Name}")]
public sealed class WyamBlogPlugin(WyamBlogOptions options, ILogger logger) : IBuildDiscoverPlugin, ISyntheticNavProvider
{
    /// <summary>File stem for a tag archive whose label contains no slug characters.</summary>
    private static readonly byte[] ArchiveFallbackSlug = [.. "tag"u8];

    /// <summary>Configured options.</summary>
    private readonly WyamBlogOptions _options = ValidateOptions(options);

    /// <summary>Logger for diagnostics.</summary>
    private readonly ILogger _logger = logger;

    /// <summary>Backing store for <see cref="SyntheticNavEntries"/>; populated synchronously in <see cref="DiscoverAsync"/>.</summary>
    private SyntheticNavEntry[] _navEntries = [];

    /// <summary>Initializes a new instance of the <see cref="WyamBlogPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public WyamBlogPlugin(WyamBlogOptions options)
        : this(options, NullLogger.Instance)
    {
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "wyam-blog"u8;

    /// <inheritdoc/>
    public PluginPriority DiscoverPriority => new(PluginBand.Earliest);

    /// <inheritdoc/>
    public IReadOnlyList<SyntheticNavEntry> SyntheticNavEntries => _navEntries;

    /// <inheritdoc/>
    public async ValueTask DiscoverAsync(BuildDiscoverContext context, CancellationToken cancellationToken)
    {
        // Publish the blog index's nav metadata up front (title/order come from the options) so the
        // section is anchored even if generation fails; the per-post entries (publish-date order)
        // come back from the generator and are merged onto the disk page nodes by the nav grafter.
        var indexEntry =
            new SyntheticNavEntry(
                DirectoryPath.FromString(_options.PostsSubdirectory).UrlJoin((UrlPath)"index.md"),
                _options.IndexTitle,
                _options.NavOrder,
                false);
        SyntheticNavEntry[] sectionEntries = [indexEntry];
        _navEntries = sectionEntries;

        var postsRoot = context.InputRoot / _options.PostsSubdirectory;
        _navEntries = await BlogContentGenerator.GenerateWithSectionEntriesAsync(
            _logger,
            new(
                postsRoot,
                context.InputRoot,
                postsRoot.File("index.md"),
                _options.IndexTitle,
                _options.EmitTagArchives,
                postsRoot / "tags",
                ArchiveFallbackSlug),
            context.SyntheticPages,
            sectionEntries,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Validates and returns <paramref name="opts"/>.</summary>
    /// <param name="opts">Options to validate.</param>
    /// <returns>The validated options.</returns>
    private static WyamBlogOptions ValidateOptions(WyamBlogOptions opts)
    {
        opts.Validate();
        return opts;
    }
}
