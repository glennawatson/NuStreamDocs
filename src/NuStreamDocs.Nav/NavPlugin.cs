// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.IO.Enumeration;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Links;
using NuStreamDocs.Nav.Logging;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Nav;

/// <summary>Discovers and renders the navigation tree, replacing <c>&lt;!--@@nav@@--&gt;</c> / <c>&lt;!--@@nav-tabs@@--&gt;</c> markers in rendered pages.</summary>
[System.Diagnostics.DebuggerDisplay("NavPlugin: {Name}")]
public sealed class NavPlugin : IBuildDiscoverPlugin, IPagePostRenderPlugin, INavNeighboursProvider
{
    /// <summary>Length of the <c>.md</c> extension stripped when computing served URLs.</summary>
    private const int MarkdownExtensionLength = 3;

    /// <summary>Bytes added when <c>.md</c> becomes <c>.html</c> (<c>.html</c> = 5, <c>.md</c> = 3).</summary>
    private const int HtmlExtensionGrowth = 2;

    /// <summary>Sentinel End value for a span that hasn't yet been patched by its enclosing section.</summary>
    private const int UnsetSpanEnd = -1;

    /// <summary>PostRender tiebreak ordering nav substitution after the theme shell wrap and TocPlugin.</summary>
    private const int PostRenderTiebreak = 2;

    /// <summary>Filename for section-level navigation overrides.</summary>
    private const string PagesFilename = ".pages";

    /// <summary>File search pattern for source documents.</summary>
    private const string MarkdownPattern = "*.md";

    /// <summary>Starting capacity for sorted file stamps.</summary>
    private const int FirstStampBucket = 16;

    /// <summary>Uses the same filename casing rules as the platform's directory search.</summary>
    private static readonly bool IgnoreSourceCase = ((ReadOnlySpan<bool>)
    [
        OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsIOS(),
        OperatingSystem.IsTvOS(), OperatingSystem.IsMacCatalyst()
    ]).Contains(true);

    /// <summary>Matches recursive <see cref="Directory.GetFiles(string, string, SearchOption)"/> enumeration rules.</summary>
    private static readonly EnumerationOptions SourceEnumeration = new() { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 };

    /// <summary>Configured option set; captured at registration time.</summary>
    private readonly NavOptions _options;

    /// <summary>Logger handed to the tree builder.</summary>
    private readonly ILogger _logger;

    /// <summary>The build-time nav tree constructed during <see cref="DiscoverAsync"/>; null until then.</summary>
    private NavNode? _root;

    /// <summary>The flat render-time nav tree consumed by <see cref="NavRenderer"/>; null until <see cref="DiscoverAsync"/> runs.</summary>
    private NavTree? _tree;

    /// <summary>Fingerprint of source files and synthetic entries used by the previous automatic build.</summary>
    private ulong _lastTreeFingerprint;

    /// <summary>True when the configured build emits directory-style served URLs.</summary>
    private bool _useDirectoryUrls;

    /// <summary>UTF-8 URL bytes → flat-tree node-index lookup, rebuilt each discover.</summary>
    private Dictionary<byte[], int>? _urlIndex;

    /// <summary>The flat-tree node array, ordered by nav order, rebuilt each discover.</summary>
    private NavNode[]? _orderedLeaves;

    /// <summary>UTF-8 path bytes → index lookup over <see cref="_orderedLeaves"/>; built lazily alongside it.</summary>
    private Dictionary<byte[], int>? _leafIndex;

    /// <summary>Per-leaf <c>[sectionStart, sectionEndExclusive)</c> spans over <see cref="_orderedLeaves"/>; built lazily alongside it.</summary>
    private (int Start, int End)[]? _sectionSpans;

    /// <summary>Initializes a new instance of the <see cref="NavPlugin"/> class with default options.</summary>
    public NavPlugin()
        : this(NavOptions.Default, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public NavPlugin(in NavOptions options)
        : this(options, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavPlugin"/> class with a logger.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="logger">Logger.</param>
    public NavPlugin(in NavOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
    }

    /// <summary>Gets the UTF-8 marker bytes the theme places where the rendered nav should land.</summary>
    public static byte[] NavMarker { get; } = [.. NavPlaceholder];

    /// <summary>Gets the UTF-8 marker bytes the theme places where the top-bar tabs should land (mkdocs-material's <c>navigation.tabs</c>).</summary>
    public static byte[] NavTabsMarker { get; } = [.. NavTabsPlaceholder];

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "nav"u8;

    /// <inheritdoc/>
    public PluginPriority DiscoverPriority => new(PluginBand.Early);

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Latest, PostRenderTiebreak);

    /// <summary>Gets the computed nav tree root; null before <see cref="DiscoverAsync"/> has run.</summary>
    public object? Root => _root;

    /// <summary>Gets the nav placeholder bytes.</summary>
    private static ReadOnlySpan<byte> NavPlaceholder => "<!--@@nav@@-->"u8;

    /// <summary>Gets the nav tabs placeholder bytes.</summary>
    private static ReadOnlySpan<byte> NavTabsPlaceholder => "<!--@@nav-tabs@@-->"u8;

    /// <inheritdoc/>
    public ValueTask DiscoverAsync(BuildDiscoverContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var useDirectoryUrls = _options.UseDirectoryUrls ?? context.UseDirectoryUrls;
        var isCurated = _options.CuratedEntries.Length > 0;
        var syntheticEntries = isCurated ? [] : CollectSyntheticNavEntries(context.Plugins);
        var fingerprint = isCurated ? 0UL : ComputeTreeFingerprint(context.InputRoot, syntheticEntries, cancellationToken);
        if (!isCurated && _root is not null && _useDirectoryUrls == useDirectoryUrls && fingerprint == _lastTreeFingerprint)
        {
            NavLoggingHelper.LogNavRebuildSkipped(_logger);
            return ValueTask.CompletedTask;
        }

        var root = isCurated
            ? CuratedNavBuilder.Build(context.InputRoot, _options.CuratedEntries, useDirectoryUrls, _logger)
            : NavTreeBuilder.Build(context.InputRoot, in _options, useDirectoryUrls, syntheticEntries, _logger);
        var tree = NavTreeFlattener.Flatten(root);
        var urlIndex = NavRenderer.BuildUrlIndex(tree);

        _useDirectoryUrls = useDirectoryUrls;
        _root = root;
        _tree = tree;
        _urlIndex = urlIndex;
        _orderedLeaves = null;
        _leafIndex = null;
        _sectionSpans = null;
        _lastTreeFingerprint = fingerprint;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> html)
    {
        if (_tree is null)
        {
            return false;
        }

        return html.IndexOf(NavPlaceholder) >= 0 || (_options.Tabs && html.IndexOf(NavTabsPlaceholder) >= 0);
    }

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        if (_tree is null)
        {
            context.Output.Write(context.Html);
            return;
        }

        var html = context.Html;
        var relativePath = context.RelativePath;
        var output = context.Output;

        // First-pass marker replacement: copy bytes through the writer, swapping
        // every recognized marker with its rendered payload.
        for (var cursor = 0; cursor < html.Length;)
        {
            var remaining = html[cursor..];
            var navIdx = remaining.IndexOf(NavPlaceholder);
            var tabsIdx = _options.Tabs ? remaining.IndexOf(NavTabsPlaceholder) : -1;

            if (navIdx < 0 && tabsIdx < 0)
            {
                Write(output, remaining);
                return;
            }

            // Pick whichever marker comes first.
            int markerOffset;
            int markerLength;
            bool isTabs;
            if (navIdx >= 0 && (tabsIdx < 0 || navIdx <= tabsIdx))
            {
                markerOffset = navIdx;
                markerLength = NavPlaceholder.Length;
                isTabs = false;
            }
            else
            {
                markerOffset = tabsIdx;
                markerLength = NavTabsPlaceholder.Length;
                isTabs = true;
            }

            Write(output, remaining[..markerOffset]);
            if (isTabs)
            {
                RenderTabs(output, relativePath);
            }
            else
            {
                RenderNav(output, relativePath);
            }

            cursor += markerOffset + markerLength;
        }
    }

    /// <summary>Looks up the previous and next leaf pages for <paramref name="relativePath"/> in the nav's natural traversal order.</summary>
    /// <param name="relativePath">Source-relative path of the current page (e.g. <c>guide/intro.md</c>).</param>
    /// <returns>The neighbours; empty fields when there is no previous or no next, or <see cref="NavNeighbours.None"/> when the page is not in the nav.</returns>
    public NavNeighbours GetNeighbours(in FilePath relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (IsRootIndex(relativePath) || !TryResolveIndex(relativePath, out var idx))
        {
            return NavNeighbours.None;
        }

        var ordered = _orderedLeaves!;
        return BoundedNeighbours(ordered, idx, 0, ordered.Length);
    }

    /// <inheritdoc/>
    public NavNeighbours GetSectionNeighbours(in FilePath relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (IsRootIndex(relativePath) || !TryResolveIndex(relativePath, out var idx))
        {
            return NavNeighbours.None;
        }

        var (start, end) = _sectionSpans![idx];

        // Section of one: no real neighbours, suppress prev/next.
        return end - start <= 1 ? NavNeighbours.None : BoundedNeighbours(_orderedLeaves!, idx, start, end);
    }

    /// <inheritdoc/>
    public bool ShouldHidePrimarySidebar(in FilePath relativePath)
    {
        if (relativePath.IsEmpty || _tree is null || _urlIndex is null)
        {
            return false;
        }

        // The docs-root index page is its own thing — landing pages still want the nav.
        if (IsRootIndex(relativePath))
        {
            return false;
        }

        var encoded = ServedUrlBytes.FromPath(relativePath, _useDirectoryUrls);
        if (!_urlIndex.TryGetValue(encoded, out var activeIdx))
        {
            return false;
        }

        // A top-level leaf has no additional pages to show in the sidebar.
        return _tree.Nodes[activeIdx] is { IsSection: false, ParentIndex: NavTree.RootIndex };
    }

    /// <summary>Identifies source snapshots that can reuse their navigation tree.</summary>
    /// <param name="inputRoot">Absolute docs root.</param>
    /// <param name="syntheticEntries">Metadata contributed by other discovery plugins.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A fingerprint of the current source files and synthetic entries.</returns>
    internal static ulong ComputeTreeFingerprint(
        in DirectoryPath inputRoot,
        IReadOnlyList<SyntheticNavEntry> syntheticEntries,
        CancellationToken cancellationToken)
    {
        var hasInputDirectory = inputRoot.Exists();
        if (!hasInputDirectory && syntheticEntries.Count is 0)
        {
            return 0UL;
        }

        XxHash3 hash = new();
        if (hasInputDirectory)
        {
            AppendFileStats(hash, inputRoot, cancellationToken);
        }

        AppendSyntheticMetadata(hash, syntheticEntries, cancellationToken);
        return hash.GetCurrentHashAsUInt64();
    }

    /// <summary>Gets the typed nav root; for use from the plugin's own assembly + tests.</summary>
    /// <returns>The nav root, or null when <see cref="DiscoverAsync"/> has not yet run.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal NavNode? GetRoot() => _root;

    /// <summary>Gathers the nav metadata contributed by any registered <see cref="ISyntheticNavProvider"/>.</summary>
    /// <param name="plugins">Every registered plugin.</param>
    /// <returns>The single provider's list when exactly one contributed (no copy), a combined list when several did, or an empty list when none.</returns>
    private static IReadOnlyList<SyntheticNavEntry> CollectSyntheticNavEntries(IPlugin[] plugins)
    {
        IReadOnlyList<SyntheticNavEntry>? single = null;
        List<SyntheticNavEntry>? combined = null;
        for (var i = 0; i < plugins.Length; i++)
        {
            if (plugins[i] is not ISyntheticNavProvider provider || provider.SyntheticNavEntries.Count == 0)
            {
                continue;
            }

            if (single is null)
            {
                single = provider.SyntheticNavEntries;
            }
            else
            {
                combined ??= [.. single];
                combined.AddRange(provider.SyntheticNavEntries);
            }
        }

        return combined ?? single ?? [];
    }

    /// <summary>Returns true when <paramref name="relativePath"/> is the docs-root <c>index.md</c>.</summary>
    /// <param name="relativePath">Source-relative page path.</param>
    /// <returns>True for the root landing page.</returns>
    private static bool IsRootIndex(in FilePath relativePath) => relativePath.Value is "index.md" or "index.MD" or "INDEX.md" or "INDEX.MD";

    /// <summary>Adds matching source files to the navigation fingerprint.</summary>
    /// <param name="hash">Fingerprint accumulator.</param>
    /// <param name="root">Absolute docs root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static void AppendFileStats(
        XxHash3 hash,
        in DirectoryPath root,
        CancellationToken cancellationToken)
    {
        var files = new FileSystemEnumerable<SourceStamp>(
            root,
            static (ref entry) => new(entry.ToSpecifiedFullPath(), entry.LastWriteTimeUtc.UtcTicks, entry.Length, IsPagesFile(entry.FileName)),
            SourceEnumeration)
        {
            ShouldIncludePredicate = static (ref entry) => !entry.IsDirectory
                && (FileSystemName.MatchesWin32Expression(MarkdownPattern, entry.FileName, IgnoreSourceCase) || IsPagesFile(entry.FileName)),
        };
        var pool = ArrayPool<SourceStamp>.Shared;
        var stamps = pool.Rent(FirstStampBucket);
        try
        {
            var count = 0;
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (count == stamps.Length)
                {
                    var larger = pool.Rent(checked(count + 1));
                    stamps.CopyTo(larger, 0);
                    pool.Return(stamps, clearArray: true);
                    stamps = larger;
                }

                stamps[count] = file;
                count++;
            }

            var ordered = stamps.AsSpan(0, count);

            // The fingerprint lists Markdown first, then .pages, each in ordinal path order.
            ordered.Sort(static (left, right) => left.IsPages == right.IsPages
                ? string.CompareOrdinal(left.Path, right.Path)
                : left.IsPages.CompareTo(right.IsPages));
            Span<long> stamp = stackalloc long[3];
            foreach (ref readonly var file in ordered)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = file.Path.AsSpan();
                stamp[0] = path.Length;
                stamp[1] = file.LastWriteUtcTicks;
                stamp[2] = file.Length;
                hash.Append(MemoryMarshal.AsBytes(stamp));
                hash.Append(MemoryMarshal.AsBytes(path));
            }
        }
        finally
        {
            pool.Return(stamps, clearArray: true);
        }
    }

    /// <summary>Checks for a section override using platform casing rules.</summary>
    /// <param name="name">Filename without the directory.</param>
    /// <returns>Whether the file is a section override.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsPagesFile(ReadOnlySpan<char> name) => FileSystemName.MatchesWin32Expression(PagesFilename, name, IgnoreSourceCase);

    /// <summary>Adds the provider entries to the navigation fingerprint.</summary>
    /// <param name="hash">Fingerprint accumulator.</param>
    /// <param name="entries">Provider entries in discovery order.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static void AppendSyntheticMetadata(
        XxHash3 hash,
        IReadOnlyList<SyntheticNavEntry> entries,
        CancellationToken cancellationToken)
    {
        Span<int> metadata = stackalloc int[5];
        for (var i = 0; i < entries.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[i];
            var path = entry.RelativePath.Value.AsSpan();
            var title = entry.Title.AsSpan();
            metadata[0] = path.Length;
            metadata[1] = title.Length;
            metadata[2] = entry.Hidden ? 1 : 0;
            metadata[3] = entry.Order.HasValue ? 1 : 0;
            metadata[4] = entry.Order.GetValueOrDefault();
            hash.Append(MemoryMarshal.AsBytes(metadata));
            hash.Append(MemoryMarshal.AsBytes(path));
            hash.Append(title);
        }
    }

    /// <summary>Builds the linearized leaves, path index, and section spans for <paramref name="root"/> in one pass.</summary>
    /// <param name="root">Nav tree root.</param>
    /// <returns>The three index pieces.</returns>
    private static (NavNode[] Leaves, Dictionary<byte[], int> Index, (int Start, int End)[] Spans)
        BuildIndex(NavNode root)
    {
        List<NavNode> leaves = [];
        List<(int Start, int End)> spans = [];
        Linearize(root, leaves, spans, 0);

        NavNode[] ordered = [.. leaves];
        Dictionary<byte[], int> index = [with(leaves.Count, ByteArrayComparer.Instance)];
        for (var i = 0; i < ordered.Length; i++)
        {
            index[Encoding.UTF8.GetBytes(ordered[i].RelativePath)] = i;
        }

        return (ordered, index, [.. spans]);
    }

    /// <summary>Pre-order walk over <paramref name="node"/>.</summary>
    /// <param name="node">Current node.</param>
    /// <param name="leaves">Leaf accumulator.</param>
    /// <param name="spans">Per-leaf enclosing-section span accumulator.</param>
    /// <param name="enclosingStart">Start index of the closest enclosing section.</param>
    private static void Linearize(
        NavNode node,
        List<NavNode> leaves,
        List<(int Start, int End)> spans,
        int enclosingStart)
    {
        if (!node.IsSection)
        {
            leaves.Add(node);
            spans.Add((enclosingStart, UnsetSpanEnd));
            return;
        }

        if (!string.IsNullOrEmpty(node.IndexPath))
        {
            leaves.Add(new(node.Title, node.IndexPath, false, []));
            spans.Add((enclosingStart, UnsetSpanEnd));
        }

        var thisStart = leaves.Count;
        for (var i = 0; i < node.Children.Length; i++)
        {
            Linearize(node.Children[i], leaves, spans, thisStart);
        }

        var thisEnd = leaves.Count;

        for (var i = thisStart; i < thisEnd; i++)
        {
            if (spans[i].End == UnsetSpanEnd)
            {
                spans[i] = (thisStart, thisEnd);
            }
        }
    }

    /// <summary>Returns prev/next neighbours of <paramref name="idx"/>, treating <c>[start, end)</c> as the bounding window.</summary>
    /// <param name="leaves">Leaf array.</param>
    /// <param name="idx">Index of the current page.</param>
    /// <param name="start">Window start (inclusive).</param>
    /// <param name="end">Window end (exclusive).</param>
    /// <returns>The bounded neighbours; empty fields when there is no neighbour on a side.</returns>
    private static NavNeighbours BoundedNeighbours(NavNode[] leaves, int idx, int start, int end)
    {
        var prevIdx = idx - 1 >= start ? idx - 1 : -1;
        var nextIdx = idx + 1 < end ? idx + 1 : -1;
        return new(
            PathOrEmpty(leaves, prevIdx),
            TitleOrEmpty(leaves, prevIdx),
            PathOrEmpty(leaves, nextIdx),
            TitleOrEmpty(leaves, nextIdx));
    }

    /// <summary>Returns the relative path at <paramref name="idx"/> or empty when out of range.</summary>
    /// <param name="leaves">Leaf array.</param>
    /// <param name="idx">Candidate index.</param>
    /// <returns>Relative path or empty.</returns>
    private static FilePath PathOrEmpty(NavNode[] leaves, int idx) =>
        idx >= 0 && idx < leaves.Length ? leaves[idx].RelativePath : default;

    /// <summary>Returns the UTF-8 title bytes at <paramref name="idx"/> or empty when out of range.</summary>
    /// <param name="leaves">Leaf array.</param>
    /// <param name="idx">Candidate index.</param>
    /// <returns>Pre-encoded title bytes or empty.</returns>
    private static byte[] TitleOrEmpty(NavNode[] leaves, int idx) =>
        idx >= 0 && idx < leaves.Length ? leaves[idx].Title : [];

    /// <summary>Encodes <paramref name="relativePath"/> as the served-page URL bytes into <paramref name="destination"/>.</summary>
    /// <param name="relativePath">Source-relative path.</param>
    /// <param name="useDirectoryUrls">True when the served site uses directory-style URLs.</param>
    /// <param name="destination">UTF-8 destination span sized for the worst-case served-path output.</param>
    /// <returns>Number of bytes written to <paramref name="destination"/>.</returns>
    private static int EncodePageUrlBytes(in FilePath relativePath, bool useDirectoryUrls, in Span<byte> destination)
    {
        var path = relativePath.Value;
        var endsWithMd = path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        var keepLength = endsWithMd ? path.Length - MarkdownExtensionLength : path.Length;
        var keptBytes = Encoding.UTF8.GetBytes(path.AsSpan(0, keepLength), destination);
        if (!endsWithMd)
        {
            return keptBytes;
        }

        if (!useDirectoryUrls)
        {
            ".html"u8.CopyTo(destination[keptBytes..]);
            return keptBytes + ".html"u8.Length;
        }

        var stem = path.AsSpan(0, keepLength);
        var lastSlash = stem.LastIndexOfAny('/', '\\');
        var fileName = lastSlash >= 0 ? stem[(lastSlash + 1)..] : stem;
        if (fileName.Equals("index", StringComparison.OrdinalIgnoreCase))
        {
            return lastSlash >= 0 ? Encoding.UTF8.GetBytes(stem[..(lastSlash + 1)], destination) : 0;
        }

        destination[keptBytes] = (byte)'/';
        return keptBytes + 1;
    }

    /// <summary>Bulk-writes <paramref name="bytes"/> into <paramref name="writer"/>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="bytes">Bytes to write.</param>
    private static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        var dst = writer.GetSpan(bytes.Length);
        bytes.CopyTo(dst);
        writer.Advance(bytes.Length);
    }

    /// <summary>Resolves <paramref name="relativePath"/> to its leaf index in the linearized leaf array, building the index lazily.</summary>
    /// <param name="relativePath">Source-relative path.</param>
    /// <param name="idx">Resolved index; -1 when not in the nav.</param>
    /// <returns>True when found.</returns>
    private bool TryResolveIndex(in FilePath relativePath, out int idx)
    {
        idx = -1;
        if (_root is null)
        {
            return false;
        }

        if (_orderedLeaves is null)
        {
            (_orderedLeaves, _leafIndex, _sectionSpans) = BuildIndex(_root);
        }

        var path = relativePath.Value;
        const int StackBufferLimit = 256;
        var maxBytes = Encoding.UTF8.GetMaxByteCount(path.Length);
        Span<byte> stackBuf = stackalloc byte[StackBufferLimit];
        var keyBuffer = maxBytes <= StackBufferLimit ? stackBuf : new byte[maxBytes];
        var written = Encoding.UTF8.GetBytes(path, keyBuffer);
        return _leafIndex!.TryGetValueByUtf8(keyBuffer[..written], out idx);
    }

    /// <summary>Renders the sidebar nav for the active page; switches between full and pruned trees per the configured options.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="relativePath">Source-relative path of the page being rendered.</param>
    private void RenderNav(IBufferWriter<byte> writer, in FilePath relativePath)
    {
        var activeIdx = ResolveActiveIndex(relativePath);

        if (_options.Prune)
        {
            NavRenderer.RenderSidebarPruned(_tree!, activeIdx, writer);
            return;
        }

        NavRenderer.RenderSidebarFull(_tree!, activeIdx, writer);
    }

    /// <summary>Renders the top-level nav as a horizontal tab bar at the position of the page's <c>&lt;!--@@nav-tabs@@--&gt;</c> marker.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="relativePath">Source-relative path of the current page; resolves which tab is active.</param>
    private void RenderTabs(IBufferWriter<byte> writer, in FilePath relativePath)
    {
        var activeIdx = ResolveActiveIndex(relativePath);
        NavRenderer.RenderTabs(_tree!, activeIdx, writer, _options.HomeTab, _options.HomeTabLabel);
    }

    /// <summary>Resolves the active flat-tree node index for <paramref name="relativePath"/>.</summary>
    /// <param name="relativePath">Source-relative path of the page being rendered.</param>
    /// <returns>Active node index, or <c>-1</c> when the page is not in the nav.</returns>
    private int ResolveActiveIndex(in FilePath relativePath)
    {
        const int StackUrlLimit = 256;
        var capacity = Encoding.UTF8.GetMaxByteCount(relativePath.Value.Length) + HtmlExtensionGrowth;
        Span<byte> stackBuf = stackalloc byte[StackUrlLimit];
        var urlBuffer = capacity <= StackUrlLimit ? stackBuf : new byte[capacity];
        var written = EncodePageUrlBytes(relativePath, _useDirectoryUrls, urlBuffer);
        return _urlIndex!.TryGetValueByUtf8(urlBuffer[..written], out var activeIdx) ? activeIdx : -1;
    }

    /// <summary>Metadata of a matching file captured while enumerating its directory.</summary>
    /// <param name="Path">Path in the format requested by the caller.</param>
    /// <param name="LastWriteUtcTicks">Last write timestamp.</param>
    /// <param name="Length">File length in bytes.</param>
    /// <param name="IsPages">Whether this is a section override.</param>
    private readonly record struct SourceStamp(string Path, long LastWriteUtcTicks, long Length, bool IsPages);
}
