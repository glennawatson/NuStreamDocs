// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Nav;

namespace NuStreamDocs.Config.DocFx;

/// <summary>Reads docfx-style <c>toc.yml</c> files and converts them into <see cref="NavEntry"/> trees.</summary>
/// <remarks>
/// Supports the narrow toc.yml subset docfx-style sites use:
/// <list type="bullet">
///   <item><description><c>- name: Title</c> + <c>href: foo.md</c> — leaf page.</description></item>
///   <item><description><c>- name: Title</c> + <c>href: subdir/toc.yml</c> — section loaded recursively.</description></item>
///   <item><description>
///     <c>- name: Title</c> + <c>href: subdir/</c> [+ <c>homepage: subdir/index.md</c>] —
///     section with optional landing page; sub-toc loaded from <c>subdir/toc.yml</c> if present.
///   </description></item>
///   <item><description><c>- name: Section</c> + <c>items:</c> + nested list — inline section without a sub-toc file.</description></item>
/// </list>
/// <c>uid:</c>-resolved cross-toc xrefs, <c>topicHref</c>, and <c>tocHref</c> overrides are not supported.
/// A reference back to a file already being read keeps its entry but does not add children.
/// </remarks>
public static class DocFxTocReader
{
    /// <summary>Initial number of entries reserved for a table-of-contents section.</summary>
    private const int InitialEntryCapacity = 8;

    /// <summary>Capacity multiplier when the entry buffer fills.</summary>
    private const int BufferGrowthFactor = 2;

    /// <summary>Columns occupied by the sequence marker before an item's body keys.</summary>
    private const int SequenceMarkerIndent = 2;

    /// <summary>Gets the default toc file name in each directory.</summary>
    public static string TocFileName => "toc.yml";

    /// <summary>Reads the docs-root <c>toc.yml</c> at <paramref name="rootDirectory"/> and returns the resolved nav tree.</summary>
    /// <param name="rootDirectory">Absolute path to the directory containing the root <c>toc.yml</c>.</param>
    /// <returns>The top-level entries; empty when no <c>toc.yml</c> is present.</returns>
    public static NavEntry[] ReadTree(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(rootDirectory);
        var rootToc = Path.Combine(rootDirectory, TocFileName);
        if (!File.Exists(rootToc))
        {
            return [];
        }

        DirectoryPath root = new(Path.GetFullPath(rootDirectory));
        TocIncludeStack active = default;
        try
        {
            return ReadOneFile(root, Path.GetFullPath(rootToc), root, ref active);
        }
        finally
        {
            active.Dispose();
        }
    }

    /// <summary>Reads <paramref name="tocFilePath"/> and resolves any nested toc references relative to <paramref name="currentDirectory"/>.</summary>
    /// <param name="rootDirectory">Site docs root (used to compute returned entry paths in forward-slash root-relative form).</param>
    /// <param name="tocFilePath">Absolute path of the toc.yml to read.</param>
    /// <param name="currentDirectory">Directory containing the toc.yml; relative refs resolve from here.</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>Decoded entries.</returns>
    private static NavEntry[] ReadOneFile(DirectoryPath rootDirectory, FilePath tocFilePath, DirectoryPath currentDirectory, ref TocIncludeStack active)
    {
        if (!active.TryEnter(tocFilePath))
        {
            return [];
        }

        try
        {
            var bytes = File.ReadAllBytes(tocFilePath);
            return ParseEntries(rootDirectory, currentDirectory, bytes, ref active);
        }
        finally
        {
            active.Leave();
        }
    }

    /// <summary>Parses one toc.yml UTF-8 byte array into entries, recursively following <c>toc.yml</c> sub-includes.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Directory of the toc.yml being parsed.</param>
    /// <param name="utf8">UTF-8 bytes.</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>Decoded entries.</returns>
    private static NavEntry[] ParseEntries(DirectoryPath rootDirectory, DirectoryPath currentDirectory, ReadOnlySpan<byte> utf8, ref TocIncludeStack active)
    {
        TocLineParser lines = new(Utf8Bom.Strip(utf8));
        return ParseSequenceAt(rootDirectory, currentDirectory, ref lines, -1, ref active);
    }

    /// <summary>Parses a YAML block-sequence whose items live at indent &gt; <paramref name="baseIndent"/>.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Directory of the toc.yml being parsed.</param>
    /// <param name="lines">Forward line cursor into the toc bytes.</param>
    /// <param name="baseIndent">Indent floor; sequence ends when an item is at or below this column.</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>Decoded entries at this depth.</returns>
    private static NavEntry[] ParseSequenceAt(
        DirectoryPath rootDirectory,
        DirectoryPath currentDirectory,
        ref TocLineParser lines,
        int baseIndent,
        ref TocIncludeStack active)
    {
        var rented = ArrayPool<NavEntry>.Shared.Rent(InitialEntryCapacity);
        var count = 0;
        try
        {
            while (lines.Peek(out var line) && line.IsSequenceItem && line.Indent > baseIndent)
            {
                var item = ParseOneItem(rootDirectory, currentDirectory, ref lines, line, ref active);
                if (count == rented.Length)
                {
                    var grown = ArrayPool<NavEntry>.Shared.Rent(rented.Length * BufferGrowthFactor);
                    Array.Copy(rented, grown, count);
                    ArrayPool<NavEntry>.Shared.Return(rented, true);
                    rented = grown;
                }

                rented[count] = item;
                count++;
            }

            if (count is 0)
            {
                return [];
            }

            var result = new NavEntry[count];
            Array.Copy(rented, result, count);
            return result;
        }
        finally
        {
            ArrayPool<NavEntry>.Shared.Return(rented, true);
        }
    }

    /// <summary>Parses a single sequence item starting at the cursor; reads its <c>name</c>/<c>href</c>/<c>homepage</c>/<c>items</c> block.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Directory of the toc.yml.</param>
    /// <param name="lines">Cursor.</param>
    /// <param name="firstLine">First line of the sequence item at the cursor.</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>The decoded entry.</returns>
    private static NavEntry ParseOneItem(DirectoryPath rootDirectory, DirectoryPath currentDirectory, ref TocLineParser lines, TocLine firstLine, ref TocIncludeStack active)
    {
        _ = lines.TryConsume(out _);
        ItemFields fields = default;
        ApplyKey(firstLine, ref fields);
        var bodyIndent = firstLine.Indent + SequenceMarkerIndent;
        while (lines.Peek(out var next) && !next.IsSequenceItem && next.Indent >= bodyIndent)
        {
            if (next.HasItemsKey)
            {
                _ = lines.TryConsume(out _);

                // mkdocs-style YAML lets items: children sit at the same column as the items key,
                // so the floor here is one less than the items column rather than equal to it.
                fields.InlineChildren = ParseSequenceAt(rootDirectory, currentDirectory, ref lines, next.Indent - 1, ref active);
                continue;
            }

            _ = lines.TryConsume(out _);
            ApplyKey(next, ref fields);
        }

        return Materialize(rootDirectory, currentDirectory, fields, ref active);
    }

    /// <summary>Stamps a key/value pair from <paramref name="line"/> into <paramref name="fields"/>.</summary>
    /// <param name="line">Parsed line.</param>
    /// <param name="fields">Accumulating fields.</param>
    private static void ApplyKey(TocLine line, ref ItemFields fields)
    {
        if (line.KeyKind is TocKey.Name)
        {
            fields.Name = line.Value;
            return;
        }

        if (line.KeyKind is TocKey.Href)
        {
            fields.Href = line.Value;
            return;
        }

        if (line.KeyKind is TocKey.Homepage)
        {
            fields.Homepage = line.Value;
        }
    }

    /// <summary>Materializes a fully-collected item's fields into a <see cref="NavEntry"/>.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Directory of the toc.yml.</param>
    /// <param name="fields">Accumulated fields.</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>The decoded entry.</returns>
    private static NavEntry Materialize(DirectoryPath rootDirectory, DirectoryPath currentDirectory, ItemFields fields, ref TocIncludeStack active)
    {
        var name = fields.Name.ToArray();
        var inlineChildren = fields.InlineChildren ?? [];
        if (inlineChildren.Length > 0)
        {
            // Inline section — `items:` provided, ignore href/homepage.
            return new(name, [], inlineChildren);
        }

        return fields.Href.IsEmpty
            ? new(name, [], [])
            : MaterializeHref(rootDirectory, currentDirectory, name, fields.Href, fields.Homepage, ref active);
    }

    /// <summary>Routes an item with a populated <c>href</c> to the right resolver.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Directory of the toc.yml.</param>
    /// <param name="name">Title bytes.</param>
    /// <param name="href">Href bytes.</param>
    /// <param name="homepage">Homepage bytes (may be empty).</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>The decoded entry.</returns>
    private static NavEntry MaterializeHref(
        DirectoryPath rootDirectory,
        DirectoryPath currentDirectory,
        byte[] name,
        ReadOnlySpan<byte> href,
        ReadOnlySpan<byte> homepage,
        ref TocIncludeStack active)
    {
        if (IsAbsoluteUrl(href))
        {
            return new(name, href.ToArray(), []);
        }

        FilePath hrefPath = new(Encoding.UTF8.GetString(href));
        if (EndsWith(href, ".yml"u8) || EndsWith(href, ".yaml"u8))
        {
            return ResolveSubToc(rootDirectory, currentDirectory, name, hrefPath, ref active);
        }

        if (href[^1] is (byte)'/' or (byte)'\\')
        {
            return ResolveDirectoryRef(rootDirectory, currentDirectory, name, hrefPath, homepage, ref active);
        }

        var rootRelative = ToRootRelative(rootDirectory, currentDirectory, hrefPath);
        return new(name, Encoding.UTF8.GetBytes(rootRelative), []);
    }

    /// <summary>Loads the sub-toc at <paramref name="hrefPath"/> and bundles its entries under a section named <paramref name="title"/>.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Directory of the parent toc.yml.</param>
    /// <param name="title">Section title (UTF-8).</param>
    /// <param name="hrefPath">Path from the href.</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>Decoded section entry.</returns>
    private static NavEntry ResolveSubToc(
        DirectoryPath rootDirectory,
        DirectoryPath currentDirectory,
        byte[] title,
        FilePath hrefPath,
        ref TocIncludeStack active)
    {
        FilePath subTocPath = new(Path.GetFullPath(Path.Combine(currentDirectory, hrefPath)));
        if (!File.Exists(subTocPath))
        {
            return new(title, [], []);
        }

        DirectoryPath subDir = new(Path.GetDirectoryName(subTocPath.Value.AsSpan()).ToString());
        var children = ReadOneFile(rootDirectory, subTocPath, subDir, ref active);
        return new(title, [], children);
    }

    /// <summary>Resolves a <c>href: subdir/</c> reference: looks for a sub-toc.yml, otherwise treats the directory as a section with the optional homepage.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Directory of the parent toc.yml.</param>
    /// <param name="title">Section title.</param>
    /// <param name="hrefPath">Directory path from the href.</param>
    /// <param name="homepage">Decoded homepage bytes (may be empty).</param>
    /// <param name="active">Files on the current include path.</param>
    /// <returns>Section entry.</returns>
    private static NavEntry ResolveDirectoryRef(
        DirectoryPath rootDirectory,
        DirectoryPath currentDirectory,
        byte[] title,
        FilePath hrefPath,
        ReadOnlySpan<byte> homepage,
        ref TocIncludeStack active)
    {
        DirectoryPath subDir = new(Path.GetFullPath(Path.Combine(currentDirectory, hrefPath)));
        var subToc = subDir.File(TocFileName);
        var children = File.Exists(subToc)
            ? ReadOneFile(rootDirectory, subToc, subDir, ref active)
            : [];

        if (homepage.IsEmpty)
        {
            return new(title, [], children);
        }

        FilePath homepagePath = new(Encoding.UTF8.GetString(homepage));
        var homepageRel = ToRootRelative(rootDirectory, currentDirectory, homepagePath);
        return new(title, Encoding.UTF8.GetBytes(homepageRel), children);
    }

    /// <summary>Returns true when <paramref name="path"/> begins with <c>http://</c> or <c>https://</c>.</summary>
    /// <param name="path">UTF-8 path bytes.</param>
    /// <returns>True for absolute http(s) URLs.</returns>
    private static bool IsAbsoluteUrl(ReadOnlySpan<byte> path) =>
        path.StartsWith("http://"u8) || path.StartsWith("https://"u8);

    /// <summary>Returns true when <paramref name="path"/> ends with <paramref name="suffix"/> (case-insensitive ASCII).</summary>
    /// <param name="path">UTF-8 path bytes.</param>
    /// <param name="suffix">Suffix to match.</param>
    /// <returns>True on match.</returns>
    private static bool EndsWith(ReadOnlySpan<byte> path, ReadOnlySpan<byte> suffix)
    {
        if (path.Length < suffix.Length)
        {
            return false;
        }

        var tail = path[^suffix.Length..];
        for (var i = 0; i < suffix.Length; i++)
        {
            var lhs = AsciiByteHelpers.ToAsciiLowerByte(tail[i]);
            if (lhs != suffix[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Resolves <paramref name="hrefPath"/> against <paramref name="currentDirectory"/> and returns it as a root-relative forward-slash path.</summary>
    /// <param name="rootDirectory">Site docs root.</param>
    /// <param name="currentDirectory">Toc.yml directory.</param>
    /// <param name="hrefPath">Path from the href.</param>
    /// <returns>Root-relative path, forward slashes.</returns>
    private static FilePath ToRootRelative(DirectoryPath rootDirectory, DirectoryPath currentDirectory, FilePath hrefPath)
    {
        FilePath absolute = new(Path.GetFullPath(Path.Combine(currentDirectory, hrefPath)));
        FilePath relative = new(Path.GetRelativePath(rootDirectory, absolute));
        return new(relative.Value.Replace('\\', '/'));
    }

    /// <summary>Field accumulator for one in-flight item.</summary>
    private ref struct ItemFields
    {
        /// <summary>Gets or sets the UTF-8 <c>name</c> bytes (display title).</summary>
        public ReadOnlySpan<byte> Name { get; set; }

        /// <summary>Gets or sets the UTF-8 <c>href</c> bytes (page, sub-toc, or directory ref).</summary>
        public ReadOnlySpan<byte> Href { get; set; }

        /// <summary>Gets or sets the UTF-8 <c>homepage</c> bytes (explicit landing page for a directory ref).</summary>
        public ReadOnlySpan<byte> Homepage { get; set; }

        /// <summary>Gets or sets the inline children when an <c>items:</c> sub-list was provided.</summary>
        public NavEntry[]? InlineChildren { get; set; }
    }
}
