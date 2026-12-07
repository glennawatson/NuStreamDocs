// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown;
using NuStreamDocs.Nav.Logging;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Nav;

/// <summary>Walks the input tree and produces the in-memory <see cref="NavNode"/> hierarchy.</summary>
internal static class NavTreeBuilder
{
    /// <summary>Markdown extension recognized when building the nav tree.</summary>
    private const string MarkdownExtension = ".md";

    /// <summary>File name of the literate-nav override (<c>.pages</c>) read from each section directory.</summary>
    private const string PagesFileName = ".pages";

    /// <summary>Number of initial Markdown bytes checked for a page heading.</summary>
    private const int HeadingPeekBytes = 4096;

    /// <summary>Builds the nav tree rooted at <paramref name="inputRoot"/>.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="options">Plugin options.</param>
    /// <returns>Root <see cref="NavNode"/>; an empty section node when the root is missing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NavNode Build(in DirectoryPath inputRoot, in NavOptions options) =>
        Build(inputRoot, in options, false, NullLogger.Instance);

    /// <summary>Builds the nav tree with an explicit served URL shape.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <returns>Root <see cref="NavNode"/>; an empty section node when the root is missing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NavNode Build(in DirectoryPath inputRoot, in NavOptions options, bool useDirectoryUrls) =>
        Build(inputRoot, in options, useDirectoryUrls, NullLogger.Instance);

    /// <summary>Builds the nav tree with logging.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="logger">Logger that receives start/complete events.</param>
    /// <returns>Root <see cref="NavNode"/>; an empty section node when the root is missing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NavNode Build(in DirectoryPath inputRoot, in NavOptions options, ILogger logger) =>
        Build(inputRoot, in options, false, logger);

    /// <summary>Builds the nav tree with an explicit served URL shape and logging.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="logger">Logger that receives start/complete events.</param>
    /// <returns>Root <see cref="NavNode"/>; an empty section node when the root is missing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NavNode Build(
        in DirectoryPath inputRoot,
        in NavOptions options,
        bool useDirectoryUrls,
        ILogger logger) =>
        Build(inputRoot, in options, useDirectoryUrls, [], logger);

    /// <summary>Builds the nav tree, grafting in <paramref name="syntheticEntries"/> for pages that never touch disk.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="syntheticEntries">Nav metadata contributed by discovery plugins for synthetic pages; empty when none.</param>
    /// <param name="logger">Logger that receives start/complete events.</param>
    /// <returns>Root <see cref="NavNode"/>; an empty section node when the root is missing.</returns>
    internal static NavNode Build(
        in DirectoryPath inputRoot,
        in NavOptions options,
        bool useDirectoryUrls,
        IReadOnlyList<SyntheticNavEntry> syntheticEntries,
        ILogger logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputRoot);

        if (!inputRoot.Exists())
        {
            NavLoggingHelper.LogNavBuildStart(logger, inputRoot, 0);
            var emptyRoot = SyntheticNavGrafter.Graft(
                new([], default, true, [], useDirectoryUrls),
                syntheticEntries,
                useDirectoryUrls);
            NavLoggingHelper.LogNavBuildComplete(logger, 0, 0, 0);
            emptyRoot.AttachParents();
            return emptyRoot;
        }

        var candidateCount = CountMarkdownFiles(inputRoot);
        NavLoggingHelper.LogNavBuildStart(logger, inputRoot, candidateCount);

        var matcher = BuildMatcher(in options);
        var rootPages = PagesFileReader.ReadOrEmpty(inputRoot.File(PagesFileName));
        var root = BuildSection(inputRoot, inputRoot, matcher, in options, useDirectoryUrls, logger, rootPages);

        // Graft in synthetic pages (generated API reference, etc.) the disk walk can't see.
        root = SyntheticNavGrafter.Graft(root, syntheticEntries, useDirectoryUrls);

        var (sections, leaves) = TallyTree(root);
        var pruned = candidateCount - leaves;
        if (pruned < 0)
        {
            // index promotion and grafted synthetic pages can produce extra leaves; clamp the displayed pruned count.
            pruned = 0;
        }

        NavLoggingHelper.LogNavBuildComplete(logger, sections, leaves, pruned);

        if (options.WarnOnOrphanPages)
        {
            ReportOrphanPages(inputRoot, root, matcher, logger);
        }

        root.AttachParents();
        return root;
    }

    /// <summary>Reads a heading that could not be determined from the start of the file.</summary>
    /// <param name="handle">Open Markdown file.</param>
    /// <param name="prefix">Bytes read at the start of the file.</param>
    /// <param name="length">File size when opened.</param>
    /// <returns>The heading text, or an empty array when there is no H1.</returns>
    /// <exception cref="EndOfStreamException">The file ended before reaching <paramref name="length"/>.</exception>
    internal static byte[] ReadFullHeading(SafeFileHandle handle, ReadOnlySpan<byte> prefix, int length)
    {
        var source = GC.AllocateUninitializedArray<byte>(length);
        prefix.CopyTo(source);
        var count = 0;
        for (var offset = prefix.Length; offset < length; offset += count)
        {
            count = RandomAccess.Read(handle, source.AsSpan(offset), offset);
            if (count is 0)
            {
                throw new EndOfStreamException();
            }
        }

        return MarkdownH1Scanner.FindFirst(source).ToArray();
    }

    /// <summary>Resolves a heading using an open Markdown file and its observed length.</summary>
    /// <param name="file">Path of the Markdown file.</param>
    /// <param name="handle">Open handle to the Markdown file.</param>
    /// <param name="length">Size observed before reading the heading.</param>
    /// <param name="prefix">Bytes already read from the start of the file.</param>
    /// <returns>The first heading text, or an empty array when there is no H1.</returns>
    internal static byte[] ReadOpenLeafHeading(in FilePath file, SafeFileHandle handle, long length, ReadOnlySpan<byte> prefix)
    {
        if (length > Array.MaxLength)
        {
            return MarkdownH1Scanner.FindFirst(File.ReadAllBytes(file)).ToArray();
        }

        if (prefix.Length == length)
        {
            return MarkdownH1Scanner.FindFirst(prefix).ToArray();
        }

        // A partial line can turn into a different heading; an unfinished front-matter
        // block can hide every heading found in the prefix.
        var completeLines = prefix[..(prefix.LastIndexOf((byte)'\n') + 1)];
        if (!completeLines.StartsWith(YamlByteScanner.FrontmatterDelimiter)
            || YamlByteScanner.TryFindFrontmatter(completeLines, out _, out _))
        {
            var heading = MarkdownH1Scanner.FindFirst(completeLines);
            if (!heading.IsEmpty)
            {
                return heading.ToArray();
            }
        }

        return length > 0
            ? ReadFullHeading(handle, prefix, (int)length)
            : MarkdownH1Scanner.FindFirst(File.ReadAllBytes(file)).ToArray();
    }

    /// <summary>
    /// Compares the on-disk markdown files (filtered by <paramref name="matcher"/>) against the leaves of the
    /// rendered nav tree and logs any path that survives the matcher but doesn't appear in the tree.
    /// </summary>
    /// <param name="inputRoot">Absolute docs input root.</param>
    /// <param name="root">Built nav tree.</param>
    /// <param name="matcher">Glob matcher used for the nav build.</param>
    /// <param name="logger">Target logger.</param>
    private static void ReportOrphanPages(in DirectoryPath inputRoot, NavNode root, Matcher? matcher, ILogger logger)
    {
        var navPaths = CollectNavLeafPaths(root);
        List<string> orphans = [];

        if (matcher is null)
        {
            // No glob filters configured; orphan candidates are every .md file under the root.
            foreach (var file in inputRoot.EnumerateFiles($"*{MarkdownExtension}", SearchOption.AllDirectories))
            {
                var rel = NavPathHelper.ToForwardSlashRelative(inputRoot, file);
                if (!navPaths.Contains(rel))
                {
                    orphans.Add(rel);
                }
            }
        }
        else
        {
            var matchResult = matcher.Execute(new DirectoryInfoWrapper(new(inputRoot)));
            foreach (var file in matchResult.Files)
            {
                var rel = file.Path.Replace('\\', '/');
                if (!navPaths.Contains(rel))
                {
                    orphans.Add(rel);
                }
            }
        }

        if (orphans.Count is 0)
        {
            return;
        }

        orphans.Sort(StringComparer.Ordinal);
        NavLoggingHelper.LogOrphanPagesHeader(logger, orphans.Count);
        for (var i = 0; i < orphans.Count; i++)
        {
            NavLoggingHelper.LogOrphanPage(logger, orphans[i]);
        }
    }

    /// <summary>Walks <paramref name="root"/> and returns the relative path of every leaf reachable through the rendered nav.</summary>
    /// <param name="root">Built nav tree.</param>
    /// <returns>Set of leaf source-relative paths (forward-slash, ordinal).</returns>
    private static HashSet<string> CollectNavLeafPaths(NavNode root)
    {
        HashSet<string> paths = [with(StringComparer.Ordinal)];
        CollectPaths(root, paths);
        return paths;
    }

    /// <summary>Recursive helper for <see cref="CollectNavLeafPaths"/>.</summary>
    /// <param name="node">Current node.</param>
    /// <param name="paths">Accumulator.</param>
    private static void CollectPaths(NavNode node, HashSet<string> paths)
    {
        if (!node.IsSection)
        {
            if (!string.IsNullOrEmpty(node.RelativePath))
            {
                _ = paths.Add(node.RelativePath);
            }

            return;
        }

        if (!string.IsNullOrEmpty(node.IndexPath))
        {
            _ = paths.Add(node.IndexPath);
        }

        var children = node.Children;
        for (var i = 0; i < children.Length; i++)
        {
            CollectPaths(children[i], paths);
        }
    }

    /// <summary>Counts every <c>.md</c> file under <paramref name="root"/> for the build-start log line.</summary>
    /// <param name="root">Absolute docs root.</param>
    /// <returns>Total markdown file count.</returns>
    private static int CountMarkdownFiles(in DirectoryPath root)
    {
        var count = 0;
        var enumerable = Directory.EnumerateFiles(root, $"*{MarkdownExtension}", SearchOption.AllDirectories);
        using var enumerator = enumerable.GetEnumerator();
        while (enumerator.MoveNext())
        {
            count++;
        }

        return count;
    }

    /// <summary>Walks <paramref name="root"/> and returns the section + leaf counts.</summary>
    /// <param name="root">Built nav root.</param>
    /// <returns>Section and leaf counts.</returns>
    private static (int Sections, int Leaves) TallyTree(NavNode root)
    {
        var sections = 0;
        var leaves = 0;
        TallyNode(root, ref sections, ref leaves);
        return (sections, leaves);
    }

    /// <summary>Recursive walk that increments <paramref name="sections"/> and <paramref name="leaves"/>.</summary>
    /// <param name="node">Current node.</param>
    /// <param name="sections">Section accumulator.</param>
    /// <param name="leaves">Leaf accumulator.</param>
    private static void TallyNode(NavNode node, ref int sections, ref int leaves)
    {
        if (!node.IsSection)
        {
            leaves++;
            return;
        }

        sections++;
        var children = node.Children;
        for (var i = 0; i < children.Length; i++)
        {
            TallyNode(children[i], ref sections, ref leaves);
        }
    }

    /// <summary>Builds a glob matcher from the include/exclude lists.</summary>
    /// <param name="options">Plugin options.</param>
    /// <returns>
    /// A configured <see cref="Matcher"/>, or <c>null</c> when no caller-supplied
    /// include/exclude patterns were set — every <c>.md</c> matches and the
    /// matcher would just add cost on the per-file path.
    /// </returns>
    private static Matcher? BuildMatcher(in NavOptions options)
    {
        // Fast path: caller didn't supply any glob filters. The directory walk already restricts
        // to *.md so there's nothing for a default include of "**/*.md" to additionally filter.
        // Skipping the matcher cuts ~13K Match() calls on the rxui corpus.
        if (options.Includes.Length is 0 && options.Excludes.Length is 0)
        {
            return null;
        }

        Matcher matcher = new(StringComparison.OrdinalIgnoreCase);
        if (options.Includes.Length is 0)
        {
            _ = matcher.AddInclude($"**/*{MarkdownExtension}");
        }
        else
        {
            for (var i = 0; i < options.Includes.Length; i++)
            {
                _ = matcher.AddInclude(options.Includes[i]);
            }
        }

        for (var i = 0; i < options.Excludes.Length; i++)
        {
            _ = matcher.AddExclude(options.Excludes[i]);
        }

        return matcher;
    }

    /// <summary>Recursively builds the <see cref="NavNode"/> for one directory.</summary>
    /// <param name="root">Absolute path to the input root (constant across recursion).</param>
    /// <param name="directory">Absolute path to the directory being built.</param>
    /// <param name="matcher">Pre-built glob matcher.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="logger">Logger for prune diagnostics.</param>
    /// <param name="pagesOverride">Author-supplied navigation overrides for the directory.</param>
    /// <returns>The section node for <paramref name="directory"/>.</returns>
    private static NavNode BuildSection(
        in DirectoryPath root,
        in DirectoryPath directory,
        Matcher? matcher,
        in NavOptions options,
        bool useDirectoryUrls,
        ILogger logger,
        in PagesFile pagesOverride)
    {
        var files = Directory.GetFiles(directory, $"*{MarkdownExtension}", SearchOption.TopDirectoryOnly);
        var subdirectories = Directory.GetDirectories(directory);

        var pageBuffer = ArrayPool<NavNode>.Shared.Rent(files.Length);
        var sectionBuffer = ArrayPool<NavNode>.Shared.Rent(subdirectories.Length);
        try
        {
            var pageCount = AppendPages(root, files, matcher, pageBuffer, useDirectoryUrls, logger);
            var sectionCount = AppendSections(root, subdirectories, matcher, in options, sectionBuffer, useDirectoryUrls, logger);

            SortPages(pageBuffer, pageCount, in options);
            SortSections(sectionBuffer, sectionCount);

            FilePath indexPath = default;
            if (options.Indexes && directory != root)
            {
                pageCount = ExtractIndexPage(pageBuffer, pageCount, out indexPath);
            }

            var children = MergeChildren(pageBuffer, pageCount, sectionBuffer, sectionCount);
            if (pagesOverride.OrderedEntries.Length > 0)
            {
                children = ApplyOrdering(children, pagesOverride.OrderedEntries, useDirectoryUrls);
            }
            else if (pagesOverride.ReverseOrder)
            {
                // `.pages` `order: desc` — flip the default ordering (e.g. a date-prefixed
                // blog section that should list newest first). MergeChildren returns a fresh
                // array, so reversing in place is safe.
                Array.Reverse(children);
            }

            var sectionTitle = ResolveSectionTitle(root, directory, indexPath, pagesOverride);
            var sectionRelative = directory == root
                ? default
                : new FilePath(NavPathHelper.ToForwardSlashRelative(root, directory).Value);

            // Sections inherit Order from their own index.md frontmatter when present, so
            // `Order: 0` on `guide/index.md` lifts the Guide section above its alpha siblings.
            var sectionOrder = indexPath.IsEmpty
                ? int.MaxValue
                : ResolveOrder(new(Path.Combine(root.Value, indexPath.Value)));
            return new(sectionTitle, sectionRelative, true, children, indexPath, useDirectoryUrls) { Order = sectionOrder, };
        }
        finally
        {
            ArrayPool<NavNode>.Shared.Return(pageBuffer, true);
            ArrayPool<NavNode>.Shared.Return(sectionBuffer, true);
        }
    }

    /// <summary>Reorders <paramref name="children"/> to match <paramref name="ordered"/> and applies any per-entry title overrides.</summary>
    /// <param name="children">Built children.</param>
    /// <param name="ordered">Awesome-pages entries (path + optional title override).</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <returns>A reordered child array.</returns>
    /// <remarks>Entries not in <paramref name="ordered"/> follow in their original order.</remarks>
    private static NavNode[] ApplyOrdering(NavNode[] children, PagesEntry[] ordered, bool useDirectoryUrls)
    {
        var result = new NavNode[children.Length];
        var taken = new bool[children.Length];
        var write = 0;
        for (var i = 0; i < ordered.Length; i++)
        {
            var entry = Encoding.UTF8.GetString(ordered[i].Path);
            for (var j = 0; j < children.Length; j++)
            {
                if (taken[j])
                {
                    continue;
                }

                if (!ChildMatches(children[j], entry))
                {
                    continue;
                }

                result[write] = ordered[i].Title.Length > 0
                    ? CloneWithTitle(children[j], ordered[i].Title, useDirectoryUrls)
                    : children[j];
                write++;
                taken[j] = true;
                break;
            }
        }

        for (var j = 0; j < children.Length; j++)
        {
            if (taken[j])
            {
                continue;
            }

            result[write] = children[j];
            write++;
        }

        return result;
    }

    /// <summary>Returns a copy of <paramref name="node"/> with <paramref name="title"/> as its display label; other fields unchanged.</summary>
    /// <param name="node">Source node.</param>
    /// <param name="title">Replacement UTF-8 title bytes.</param>
    /// <param name="useDirectoryUrls">URL-shape flag forwarded to the constructor.</param>
    /// <returns>New node carrying the same children and order.</returns>
    private static NavNode CloneWithTitle(NavNode node, byte[] title, bool useDirectoryUrls) =>
        new(title, node.RelativePath, node.IsSection, node.Children, node.IndexPath, useDirectoryUrls) { Order = node.Order, };

    /// <summary>Determines whether <paramref name="node"/> is named by <paramref name="entry"/> (file name with or without <c>.md</c>, or section directory name).</summary>
    /// <param name="node">Candidate child.</param>
    /// <param name="entry">Entry text from <c>nav:</c>.</param>
    /// <returns>True on a match.</returns>
    private static bool ChildMatches(NavNode node, string entry)
    {
        if (node.IsSection)
        {
            var sectionName = node.RelativePath.Value.AsSpan();
            var slash = sectionName.LastIndexOf('/');
            if (slash >= 0)
            {
                sectionName = sectionName[(slash + 1)..];
            }

            return sectionName.Equals(entry, StringComparison.OrdinalIgnoreCase);
        }

        var fileName = Path.GetFileName(node.RelativePath.Value.AsSpan());
        if (fileName.Equals(entry, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var bare = Path.GetFileNameWithoutExtension(node.RelativePath.Value.AsSpan());
        return bare.Equals(entry, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Appends matching markdown files as page nodes.</summary>
    /// <param name="root">Absolute input root.</param>
    /// <param name="files">Files in the current directory.</param>
    /// <param name="matcher">Glob matcher.</param>
    /// <param name="buffer">Destination buffer; rented by the caller.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="logger">Logger for prune diagnostics.</param>
    /// <returns>Number of pages written into <paramref name="buffer"/>.</returns>
    private static int AppendPages(
        in DirectoryPath root,
        string[] files,
        Matcher? matcher,
        NavNode[] buffer,
        bool useDirectoryUrls,
        ILogger logger)
    {
        var count = 0;
        for (var i = 0; i < files.Length; i++)
        {
            FilePath file = files[i];
            var relative = NavPathHelper.ToForwardSlashRelative(root, file);
            if (matcher is not null)
            {
                var match = matcher.Match(relative);
                if (!match.HasMatches)
                {
                    NavLoggingHelper.LogNavPruned(logger, relative.Value, "glob excluded");
                    continue;
                }
            }

            var page = ReadLeaf(file, relative, useDirectoryUrls);
            if (page is null)
            {
                NavLoggingHelper.LogNavPruned(logger, relative.Value, "frontmatter not_in_nav");
                continue;
            }

            buffer[count] = page;
            count++;
        }

        return count;
    }

    /// <summary>Reads the front-matter <c>Order:</c> integer for <paramref name="file"/>; defaults to <see cref="int.MaxValue"/> when absent.</summary>
    /// <param name="file">Absolute markdown file path.</param>
    /// <returns>The explicit order, or <see cref="int.MaxValue"/> meaning "unordered".</returns>
    private static int ResolveOrder(in FilePath file) =>
        FrontmatterOrderReader.TryRead(file, out var order) ? order : int.MaxValue;

    /// <summary>Picks the section's display title, preferring an explicit <c>.pages</c> override, then index-page front-matter, then the humanised directory name.</summary>
    /// <param name="root">Absolute docs root.</param>
    /// <param name="directory">Section directory.</param>
    /// <param name="indexPath">Source-relative path of the section's index page; empty when the section has none.</param>
    /// <param name="pagesOverride">Parsed <c>.pages</c> file contents.</param>
    /// <returns>UTF-8 title bytes; empty for the docs root.</returns>
    private static byte[] ResolveSectionTitle(
        in DirectoryPath root,
        in DirectoryPath directory,
        in FilePath indexPath,
        in PagesFile pagesOverride)
    {
        if (pagesOverride.Title.Length > 0)
        {
            return [.. pagesOverride.Title];
        }

        return directory == root
            ? []
            : ResolveIndexFrontmatterTitle(root, indexPath)
              ?? Path.GetFileName(directory.Value.AsSpan()).HumanizePathName();
    }

    /// <summary>Reads a leaf's visibility, order and title from one open file.</summary>
    /// <param name="file">Absolute markdown file path.</param>
    /// <param name="relative">Source-relative page path.</param>
    /// <param name="useDirectoryUrls">Whether to generate directory-style links.</param>
    /// <returns>The page, or null when excluded by frontmatter.</returns>
    private static NavNode? ReadLeaf(in FilePath file, in FilePath relative, bool useDirectoryUrls)
    {
        using var handle = File.OpenHandle(file);
        var length = RandomAccess.GetLength(handle);
        Span<byte> buffer = stackalloc byte[HeadingPeekBytes];
        var read = RandomAccess.Read(handle, length > 0 ? buffer[..(int)Math.Min(buffer.Length, length)] : buffer, 0);
        var prefix = buffer[..read];

        // The heading scan can look further than the file-based YAML readers.
        var frontmatter = prefix[..(int)Math.Min(Math.Min(length, read), YamlByteScanner.FilePrefixLength)];
        if ((FrontmatterFlagReader.ReadFlags(frontmatter) & PageFlags.NotInNav) != 0)
        {
            return null;
        }

        var title = FrontmatterTitleReader.ParseBytes(frontmatter);
        if (title is not [_, ..])
        {
            var heading = ReadOpenLeafHeading(file, handle, length, prefix);
            title = heading.Length > 0 ? heading : Path.GetFileNameWithoutExtension(file.Value.AsSpan()).HumanizePathName();
        }

        var order = FrontmatterOrderReader.TryParse(frontmatter, out var parsed) ? parsed : int.MaxValue;
        return new(title, relative, false, [], useDirectoryUrls) { Order = order };
    }

    /// <summary>Reads the section's index page frontmatter <c>title:</c> field, returning null when missing or unreadable.</summary>
    /// <param name="root">Absolute input root used to resolve <paramref name="indexPath"/>.</param>
    /// <param name="indexPath">Source-relative path to the section's index page; empty when the section has none.</param>
    /// <returns>The frontmatter title bytes, or null when absent — letting the caller fall back to the directory name.</returns>
    private static byte[]? ResolveIndexFrontmatterTitle(in DirectoryPath root, in FilePath indexPath)
    {
        if (indexPath.IsEmpty)
        {
            return null;
        }

        var absolute = Path.Combine(root.Value, indexPath.Value);
        var title = FrontmatterTitleReader.ReadBytes(absolute);
        return title is [_, ..] ? title : null;
    }

    /// <summary>Appends non-empty subdirectories as section nodes.</summary>
    /// <param name="root">Absolute input root.</param>
    /// <param name="subdirectories">Subdirectories of the current section.</param>
    /// <param name="matcher">Glob matcher.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="buffer">Destination buffer; rented by the caller.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="logger">Logger for prune diagnostics.</param>
    /// <returns>Number of sections written into <paramref name="buffer"/>.</returns>
    private static int AppendSections(
        in DirectoryPath root,
        string[] subdirectories,
        Matcher? matcher,
        in NavOptions options,
        NavNode[] buffer,
        bool useDirectoryUrls,
        ILogger logger)
    {
        var count = 0;
        for (var i = 0; i < subdirectories.Length; i++)
        {
            DirectoryPath directory = subdirectories[i];
            var pagesOverride = PagesFileReader.ReadOrEmpty(directory.File(PagesFileName));
            if (pagesOverride.Hide)
            {
                var hiddenRelative = NavPathHelper.ToForwardSlashRelative(root, directory);
                NavLoggingHelper.LogNavPruned(logger, hiddenRelative.Value, ".pages hide:true");
                continue;
            }

            var node = BuildSection(root, directory, matcher, in options, useDirectoryUrls, logger, pagesOverride);
            if (options.HideEmptySections && node.Children.Length == 0)
            {
                NavLoggingHelper.LogNavPruned(logger, node.RelativePath.Value, "empty section");
                continue;
            }

            buffer[count] = node;
            count++;
        }

        return count;
    }

    /// <summary>Removes the section's <c>index.md</c> (or <c>README.md</c>) page from <paramref name="buffer"/>, returning its source-relative path via <paramref name="indexPath"/>.</summary>
    /// <param name="buffer">Page buffer.</param>
    /// <param name="count">Current page count.</param>
    /// <param name="indexPath">Set to the index page's source-relative path on success; empty when no index was found.</param>
    /// <returns>The new page count.</returns>
    private static int ExtractIndexPage(NavNode[] buffer, int count, out FilePath indexPath)
    {
        indexPath = default;
        for (var i = 0; i < count; i++)
        {
            var name = Path.GetFileNameWithoutExtension(buffer[i].RelativePath);
            if (!string.Equals(name, "index", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, "README", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            indexPath = buffer[i].RelativePath;
            for (var j = i + 1; j < count; j++)
            {
                buffer[j - 1] = buffer[j];
            }

            return count - 1;
        }

        return count;
    }

    /// <summary>Sorts pages by the configured ordering rule.</summary>
    /// <param name="buffer">Page buffer.</param>
    /// <param name="count">Valid page count.</param>
    /// <param name="options">Plugin options.</param>
    private static void SortPages(NavNode[] buffer, int count, in NavOptions options)
    {
        switch (options.SortBy)
        {
            case NavSortBy.FileName:
                {
                    Array.Sort(buffer, 0, count, NavNodeFileNameComparer.Instance);
                    break;
                }

            case NavSortBy.Title:
                {
                    Array.Sort(buffer, 0, count, NavNodeTitleComparer.Instance);
                    break;
                }

            case NavSortBy.None:
                {
                    break;
                }
        }
    }

    /// <summary>Sorts sections by directory name.</summary>
    /// <param name="buffer">Section buffer.</param>
    /// <param name="count">Valid section count.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SortSections(NavNode[] buffer, int count) =>
        Array.Sort(buffer, 0, count, NavNodeFileNameComparer.Instance);

    /// <summary>Merges the page and section buffers into a single right-sized child array.</summary>
    /// <param name="pages">Page buffer.</param>
    /// <param name="pageCount">Valid page count.</param>
    /// <param name="sections">Section buffer.</param>
    /// <param name="sectionCount">Valid section count.</param>
    /// <returns>The merged children array.</returns>
    private static NavNode[] MergeChildren(NavNode[] pages, int pageCount, NavNode[] sections, int sectionCount)
    {
        var total = pageCount + sectionCount;
        if (total == 0)
        {
            return [];
        }

        var children = new NavNode[total];
        Array.Copy(pages, 0, children, 0, pageCount);
        Array.Copy(sections, 0, children, pageCount, sectionCount);

        // Re-sort the merged set when any child carries an explicit Order so
        // pages and sections interleave by their authored position. The
        // historical pages-first-sections-last layout is preserved when no
        // child has an Order — sites without the new frontmatter render exactly
        // as before.
        if (HasExplicitOrder(children))
        {
            Array.Sort(children, NavNodeFileNameComparer.Instance);
        }

        return children;
    }

    /// <summary>Returns true when any node in <paramref name="children"/> carries an explicit Order (i.e. not the unordered <see cref="int.MaxValue"/> sentinel).</summary>
    /// <param name="children">Child node array.</param>
    /// <returns>True when at least one child has Order &lt; <see cref="int.MaxValue"/>.</returns>
    private static bool HasExplicitOrder(NavNode[] children)
    {
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i].Order != int.MaxValue)
            {
                return true;
            }
        }

        return false;
    }
}
