// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Nav;

/// <summary>Builds a <see cref="NavNode"/> tree from a curated <see cref="NavEntry"/> array (mkdocs.yml <c>nav:</c> or docfx <c>toc.yml</c>).</summary>
internal static class CuratedNavBuilder
{
    /// <summary>Gets uTF-8 markdown extension bytes.</summary>
    private static ReadOnlySpan<byte> MarkdownExtensionBytes => ".md"u8;

    /// <summary>Builds the nav tree from <paramref name="entries"/>.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="entries">Top-level curated entries.</param>
    /// <returns>Root <see cref="NavNode"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NavNode Build(in DirectoryPath inputRoot, NavEntry[] entries) =>
        Build(inputRoot, entries, false, NullLogger.Instance);

    /// <summary>Builds the nav tree from <paramref name="entries"/> with an explicit served URL shape.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="entries">Top-level curated entries.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <returns>Root <see cref="NavNode"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NavNode Build(in DirectoryPath inputRoot, NavEntry[] entries, bool useDirectoryUrls) =>
        Build(inputRoot, entries, useDirectoryUrls, NullLogger.Instance);

    /// <summary>Builds the nav tree from <paramref name="entries"/> with a logger for orphan / missing-file diagnostics.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="entries">Top-level curated entries.</param>
    /// <param name="logger">Logger.</param>
    /// <returns>Root <see cref="NavNode"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NavNode Build(in DirectoryPath inputRoot, NavEntry[] entries, ILogger logger) =>
        Build(inputRoot, entries, false, logger);

    /// <summary>Builds the nav tree from <paramref name="entries"/> with a logger for orphan / missing-file diagnostics.</summary>
    /// <param name="inputRoot">Absolute path to the docs root.</param>
    /// <param name="entries">Top-level curated entries.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="logger">Logger.</param>
    /// <returns>Root <see cref="NavNode"/>.</returns>
    internal static NavNode Build(in DirectoryPath inputRoot, NavEntry[] entries, bool useDirectoryUrls, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputRoot);

        var children = new NavNode[entries.Length];
        var written = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            var built = BuildEntry(inputRoot, entries[i], useDirectoryUrls, logger);
            if (built is null)
            {
                continue;
            }

            children[written] = built;
            written++;
        }

        if (written != entries.Length)
        {
            var trimmed = new NavNode[written];
            Array.Copy(children, trimmed, written);
            children = trimmed;
        }

        NavNode root = new([], default, true, children, useDirectoryUrls);
        root.AttachParents();
        return root;
    }

    /// <summary>Builds one entry into a <see cref="NavNode"/>; returns null when the entry is malformed.</summary>
    /// <param name="inputRoot">Docs root.</param>
    /// <param name="entry">Curated entry.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="logger">Logger for diagnostics.</param>
    /// <returns>The built node or null.</returns>
    private static NavNode? BuildEntry(
        in DirectoryPath inputRoot,
        in NavEntry entry,
        bool useDirectoryUrls,
        ILogger logger)
    {
        if (entry.IsSection)
        {
            return BuildSectionEntry(inputRoot, entry, useDirectoryUrls, logger);
        }

        return entry.Path is { Length: > 0 } ? BuildLeafEntry(inputRoot, entry, useDirectoryUrls) : null;
    }

    /// <summary>Builds a leaf page or external-link node.</summary>
    /// <param name="inputRoot">Docs root.</param>
    /// <param name="entry">Leaf entry.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <returns>Node.</returns>
    private static NavNode BuildLeafEntry(in DirectoryPath inputRoot, in NavEntry entry, bool useDirectoryUrls)
    {
        FilePath path = Encoding.UTF8.GetString(entry.Path);
        var isExternal = NavPathHelper.IsExternalHttpUrl(entry.Path);
        var title = ResolveTitle(inputRoot, entry, path, isExternal);
        return isExternal
            ? NavNode.CreateExternalLeaf(title, path, entry.Path)
            : new(title, path, false, [], useDirectoryUrls);
    }

    /// <summary>Builds a section node and its children.</summary>
    /// <param name="inputRoot">Docs root.</param>
    /// <param name="entry">Section entry.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    /// <param name="logger">Logger.</param>
    /// <returns>Section node.</returns>
    private static NavNode BuildSectionEntry(
        in DirectoryPath inputRoot,
        in NavEntry entry,
        bool useDirectoryUrls,
        ILogger logger)
    {
        var children = new NavNode[entry.Children.Length];
        var written = 0;
        for (var i = 0; i < entry.Children.Length; i++)
        {
            var built = BuildEntry(inputRoot, entry.Children[i], useDirectoryUrls, logger);
            if (built is null)
            {
                continue;
            }

            children[written] = built;
            written++;
        }

        if (written != children.Length)
        {
            var trimmed = new NavNode[written];
            Array.Copy(children, trimmed, written);
            children = trimmed;
        }

        byte[] title = entry.Title is { Length: > 0 } ? [.. entry.Title] : [];
        FilePath indexPath = entry.Path is { Length: > 0 } ? Encoding.UTF8.GetString(entry.Path) : null;
        return new(title, indexPath, true, children, indexPath, useDirectoryUrls);
    }

    /// <summary>Resolves a leaf entry's display title — explicit, then front-matter <c>title:</c>, then file stem.</summary>
    /// <param name="inputRoot">Docs root.</param>
    /// <param name="entry">Leaf entry.</param>
    /// <param name="path">Decoded path.</param>
    /// <param name="isExternal">Whether the entry is an external URL.</param>
    /// <returns>Title bytes.</returns>
    private static byte[] ResolveTitle(in DirectoryPath inputRoot, in NavEntry entry, in FilePath path, bool isExternal)
    {
        if (entry.Title is { Length: > 0 })
        {
            return [.. entry.Title];
        }

        return isExternal || !PathLooksLikeMarkdown(entry.Path)
            ? Encoding.UTF8.GetBytes(path.FileNameWithoutExtension)
            : FrontmatterTitleReader.ReadBytes(inputRoot.File(path.Value))
               ?? Encoding.UTF8.GetBytes(path.FileNameWithoutExtension);
    }

    /// <summary>Returns true when the UTF-8 path ends with <c>.md</c> (case-insensitive ASCII).</summary>
    /// <param name="path">UTF-8 path bytes.</param>
    /// <returns>True when markdown-shaped.</returns>
    private static bool PathLooksLikeMarkdown(ReadOnlySpan<byte> path)
    {
        if (path.Length < MarkdownExtensionBytes.Length)
        {
            return false;
        }

        var tail = path[^MarkdownExtensionBytes.Length..];
        for (var i = 0; i < MarkdownExtensionBytes.Length; i++)
        {
            var lhs = AsciiByteHelpers.ToAsciiLowerByte(tail[i]);
            if (lhs != MarkdownExtensionBytes[i])
            {
                return false;
            }
        }

        return true;
    }
}
