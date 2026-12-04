// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Feed;

/// <summary>
/// Plugin that emits RSS / Atom feeds for the configured posts
/// directory. Generated files land under
/// <c>{OutputRoot}/{OutputSubdirectory}/feed.xml</c> (RSS) and
/// <c>atom.xml</c> (Atom).
/// </summary>
/// <param name="options">Feed generation options.</param>
/// <param name="timeProvider">Supplies feed generation timestamps.</param>
/// <param name="logger">Receives feed generation diagnostics.</param>
[System.Diagnostics.DebuggerDisplay("FeedPlugin: {Name}")]
public sealed class FeedPlugin(FeedOptions options, TimeProvider timeProvider, ILogger logger) : IBuildConfigurePlugin, IBuildFinalizePlugin
{
    /// <summary>Configured options.</summary>
    private readonly FeedOptions _options = ValidateOptions(options);

    /// <summary>Wall-clock provider.</summary>
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <summary>Receives feed generation diagnostics.</summary>
    private readonly ILogger _logger = logger;

    /// <summary>Input root captured from the configure phase.</summary>
    private DirectoryPath _inputRoot;

    /// <summary>Whether published posts use trailing-slash URLs.</summary>
    private bool _useDirectoryUrls;

    /// <summary>Initializes a new instance of the <see cref="FeedPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public FeedPlugin(FeedOptions options)
        : this(options, TimeProvider.System, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="FeedPlugin"/> class with a custom clock.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="timeProvider">Wall-clock provider.</param>
    public FeedPlugin(FeedOptions options, TimeProvider timeProvider)
        : this(options, timeProvider, NullLogger.Instance)
    {
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "feed"u8;

    /// <inheritdoc/>
    public PluginPriority ConfigurePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority FinalizePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _inputRoot = context.InputRoot;
        _useDirectoryUrls = context.UseDirectoryUrls;
        _ = cancellationToken;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (_options.Formats == FeedFormats.None || _inputRoot.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        var postsRoot = Path.Combine(_inputRoot, _options.PostsSubdirectory);
        var posts = BlogPostScanner.Scan(postsRoot, _inputRoot);
        if (posts.Length == 0)
        {
            return ValueTask.CompletedTask;
        }

        var outputDir = Path.Combine(context.OutputRoot, _options.OutputSubdirectory);
        _ = Directory.CreateDirectory(outputDir);
        var generatedAt = _timeProvider.GetUtcNow();
        _ = FeedEmitter.WriteEnabledFormats(_options, outputDir, posts, generatedAt, _useDirectoryUrls, _logger);

        return ValueTask.CompletedTask;
    }

    /// <summary>Validates and returns <paramref name="opts"/>.</summary>
    /// <param name="opts">Options to validate.</param>
    /// <returns>The validated options.</returns>
    private static FeedOptions ValidateOptions(FeedOptions opts)
    {
        opts.Validate();
        return opts;
    }
}
