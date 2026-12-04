// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Blog.MkDocs;

/// <summary>
/// Mkdocs-material-style blog plugin: reads posts under
/// <c>{BlogSubdirectory}/posts/</c> and registers an index plus category
/// archives as synthetic pages on the build context before page discovery —
/// nothing lands on disk in the source tree.
/// </summary>
/// <param name="options">Blog generation options.</param>
/// <param name="logger">Receives blog generation diagnostics.</param>
[System.Diagnostics.DebuggerDisplay("MkDocsBlogPlugin: {Name}")]
public sealed class MkDocsBlogPlugin(MkDocsBlogOptions options, ILogger logger) : IBuildDiscoverPlugin, ISyntheticNavProvider
{
    /// <summary>Archive slug for a category with no filename-safe characters.</summary>
    private static readonly byte[] CategoryFallbackSlug = [.. "category"u8];

    /// <summary>Configured options.</summary>
    private readonly MkDocsBlogOptions _options = ValidateOptions(options);

    /// <summary>Navigation metadata for the configured blog index.</summary>
    private readonly SyntheticNavEntry _indexEntry = new(
        DirectoryPath.FromString(options.BlogSubdirectory).UrlJoin((UrlPath)"index.md"),
        options.IndexTitle,
        options.NavOrder,
        false);

    /// <summary>Logger for diagnostics.</summary>
    private readonly ILogger _logger = logger;

    /// <summary>Backing store for <see cref="SyntheticNavEntries"/>; populated synchronously in <see cref="DiscoverAsync"/>.</summary>
    private SyntheticNavEntry[] _navEntries = [];

    /// <summary>Initializes a new instance of the <see cref="MkDocsBlogPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public MkDocsBlogPlugin(MkDocsBlogOptions options)
        : this(options, NullLogger.Instance)
    {
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "mkdocs-blog"u8;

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
        _navEntries = [_indexEntry];

        var blogRoot = context.InputRoot / _options.BlogSubdirectory;
        var postEntries = await BlogContentGenerator.GenerateAsync(
            _logger,
            new(
                blogRoot / "posts",
                context.InputRoot,
                blogRoot.File("index.md"),
                _options.IndexTitle,
                _options.EmitCategoryArchives,
                blogRoot / "category",
                CategoryFallbackSlug),
            context.SyntheticPages,
            cancellationToken).ConfigureAwait(false);

        if (postEntries.Length is not 0)
        {
            _navEntries = [_indexEntry, .. postEntries];
        }
    }

    /// <summary>Validates and returns <paramref name="opts"/>.</summary>
    /// <param name="opts">Options to validate.</param>
    /// <returns>The validated options.</returns>
    private static MkDocsBlogOptions ValidateOptions(MkDocsBlogOptions opts)
    {
        opts.Validate();
        return opts;
    }
}
