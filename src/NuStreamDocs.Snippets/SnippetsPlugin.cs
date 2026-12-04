// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Snippets;

/// <summary>
/// Snippets plugin (pymdownx.snippets). Resolves <c>--8&lt;-- "file"</c> and
/// <c>--8&lt;-- "file#section"</c> includes inline at preprocess time, reading
/// from a configurable base directory (defaults to the build's docs root).
/// Section boundaries inside snippet files are marked with HTML comments
/// (<c>&lt;!-- @section name --&gt;</c> ... <c>&lt;!-- @endsection --&gt;</c>).
/// Recursive includes are bounded; missing files render as a fenced-code
/// error block.
/// </summary>
[System.Diagnostics.DebuggerDisplay("SnippetsPlugin: {Name}")]
public sealed class SnippetsPlugin : IBuildConfigurePlugin, IPagePreRenderPlugin
{
    /// <summary>Rough bytes per appended include marker, used to size the combined buffer.</summary>
    private const int AutoAppendMarkerEstimate = 64;

    /// <summary>Optional override for the snippet base directory; empty means use the build's input root.</summary>
    private readonly DirectoryPath _baseDirectoryOverride;

    /// <summary>Snippet files appended to every page that has not opted out.</summary>
    private readonly byte[][] _autoAppend;

    /// <summary>Resolved base directory captured at configure time.</summary>
    private DirectoryPath _baseDirectory;

    /// <summary>Build-scoped cache of resolved snippet bytes, keyed by include-path bytes.</summary>
    private ConcurrentDictionary<byte[], byte[]> _fileCache = new(ByteArrayComparer.Instance);

    /// <summary>Initializes a new instance of the <see cref="SnippetsPlugin"/> class with no base-directory override (defaults to the build's docs root).</summary>
    public SnippetsPlugin()
        : this(default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SnippetsPlugin"/> class with a caller-supplied base directory.</summary>
    /// <param name="baseDirectory">Absolute path to the snippet root, or <see langword="default"/> to use the docs root.</param>
    public SnippetsPlugin(in DirectoryPath baseDirectory)
        : this(baseDirectory, [])
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SnippetsPlugin"/> class that appends snippet files to every page.</summary>
    /// <param name="baseDirectory">Absolute path to the snippet root, or <see langword="default"/> to use the docs root.</param>
    /// <param name="autoAppend">UTF-8 snippet paths, resolved like <c>--8&lt;-- "file"</c> includes, appended in order to the end of every page.</param>
    public SnippetsPlugin(in DirectoryPath baseDirectory, byte[][] autoAppend)
    {
        ArgumentNullException.ThrowIfNull(autoAppend);
        _baseDirectoryOverride = baseDirectory;
        _autoAppend = autoAppend;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "snippets"u8;

    /// <inheritdoc/>
    public PluginPriority ConfigurePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority PreRenderPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _baseDirectory = _baseDirectoryOverride.IsEmpty ? context.InputRoot : _baseDirectoryOverride;
        _fileCache = new(ByteArrayComparer.Instance);
        _ = cancellationToken;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> source) => _autoAppend.Length > 0 || source.IndexOf("--8<--"u8) >= 0;

    /// <inheritdoc/>
    public void PreRender(in PagePreRenderContext context)
    {
        var source = context.Source;
        var writer = context.Output;
        if (_baseDirectory.IsEmpty)
        {
            writer.Write(source);
            return;
        }

        if (_autoAppend.Length is 0 || IsAutoAppendDisabled(source))
        {
            SnippetsRewriter.Rewrite(source, _baseDirectory, _fileCache, writer);
            return;
        }

        // Appending include markers to the source reuses the normal include resolution, cache and cycle guard.
        ArrayBufferWriter<byte> combined = new(source.Length + (_autoAppend.Length * AutoAppendMarkerEstimate));
        combined.Write(source);
        for (var i = 0; i < _autoAppend.Length; i++)
        {
            combined.Write("\n\n--8<-- \""u8);
            combined.Write(_autoAppend[i]);
            combined.Write("\"\n"u8);
        }

        SnippetsRewriter.Rewrite(combined.WrittenSpan, _baseDirectory, _fileCache, writer);
    }

    /// <summary>Returns true when the page frontmatter sets <c>snippets_auto_append: false</c>.</summary>
    /// <param name="source">UTF-8 markdown source including frontmatter.</param>
    /// <returns>True when auto-append is disabled for the page.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAutoAppendDisabled(ReadOnlySpan<byte> source) =>
        FrontmatterValueExtractor.GetScalar(source, "snippets_auto_append"u8).SequenceEqual("false"u8);
}
