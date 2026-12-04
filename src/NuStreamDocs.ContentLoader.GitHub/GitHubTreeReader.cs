// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using NuStreamDocs.Common;

namespace NuStreamDocs.ContentLoader.GitHub;

/// <summary>Streams a GitHub recursive git-tree response into the Markdown files to pull, byte-first, with a forward-only <see cref="Utf8JsonReader"/> — never the whole document model.</summary>
internal static class GitHubTreeReader
{
    /// <summary>Byte length of the <c>.md</c> suffix.</summary>
    private const int MarkdownSuffixLength = 3;

    /// <summary>Initial capacity for the path and URL scratch buffers.</summary>
    private const int ScratchByteCapacity = 128;

    /// <summary>Extracts the Markdown blobs under <paramref name="sourcePath"/> from a tree response.</summary>
    /// <param name="treeJson">UTF-8 JSON from the git-trees API.</param>
    /// <param name="repo">Repository reference (used to build raw-content URLs).</param>
    /// <param name="sourcePath">Repository subdirectory to include (empty = whole repo).</param>
    /// <param name="routePrefix">Local subdirectory the files are mounted under (empty = repo-relative).</param>
    /// <returns>One entry per Markdown file found.</returns>
    /// <exception cref="ContentLoaderException">When the response is not valid JSON.</exception>
    internal static RawDocumentEntry[] Read(
        byte[] treeJson,
        in GitHubRepoRef repo,
        ReadOnlySpan<byte> sourcePath,
        ReadOnlySpan<byte> routePrefix)
    {
        ArgumentNullException.ThrowIfNull(treeJson);
        var routeBase = NormalizeRouteBase(routePrefix);

        List<RawDocumentEntry> entries = [];
        try
        {
            Utf8JsonReader reader = new(treeJson);
            if (!AdvanceToTreeArray(ref reader))
            {
                return [];
            }

            using var path = PageBuilderPool.Rent(ScratchByteCapacity);
            using var scratch = PageBuilderPool.Rent(ScratchByteCapacity);
            while (ReadToken(ref reader) != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.StartObject)
                {
                    reader.Skip();
                    continue;
                }

                var isBlob = ReadNode(ref reader, path.Writer);
                if (TryBuildEntry(path.Writer.WrittenSpan, isBlob, in repo, sourcePath, routeBase, scratch.Writer, out var entry))
                {
                    entries.Add(entry);
                }
            }
        }
        catch (JsonException ex)
        {
            throw new ContentLoaderException("GitHub tree response is not valid JSON.", ex);
        }

        return [.. entries];
    }

    /// <summary>Advances a reader over a complete JSON input.</summary>
    /// <param name="reader">The reader to advance.</param>
    /// <returns>The token at the new position.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonTokenType ReadToken(ref Utf8JsonReader reader)
    {
        // The input is a final block: truncation inside a container or property throws.
        _ = reader.Read();
        return reader.TokenType;
    }

    /// <summary>Advances <paramref name="reader"/> to the start of the root object's <c>tree</c> array.</summary>
    /// <param name="reader">Reader at the document start.</param>
    /// <returns><see langword="true"/> when a <c>tree</c> array was found.</returns>
    private static bool AdvanceToTreeArray(ref Utf8JsonReader reader)
    {
        if (ReadToken(ref reader) != JsonTokenType.StartObject)
        {
            return false;
        }

        while (ReadToken(ref reader) == JsonTokenType.PropertyName)
        {
            var isTree = reader.ValueTextEquals("tree"u8);
            var value = ReadToken(ref reader);

            if (isTree)
            {
                return value == JsonTokenType.StartArray;
            }

            reader.Skip();
        }

        return false;
    }

    /// <summary>Reads one tree-node object's <c>path</c> and <c>type</c> properties; the reader ends on the node's <c>}</c>.</summary>
    /// <param name="reader">Reader at the node's <c>{</c>.</param>
    /// <param name="path">Destination for the node's path bytes, which remain empty when absent.</param>
    /// <returns>Whether the node is a <c>blob</c>.</returns>
    private static bool ReadNode(ref Utf8JsonReader reader, ArrayBufferWriter<byte> path)
    {
        path.ResetWrittenCount();
        var isBlob = false;
        while (ReadToken(ref reader) == JsonTokenType.PropertyName)
        {
            var isPath = reader.ValueTextEquals("path"u8);
            var isType = reader.ValueTextEquals("type"u8);
            var value = ReadToken(ref reader);

            if (isPath && value == JsonTokenType.String)
            {
                path.ResetWrittenCount();
                var written = reader.CopyString(path.GetSpan(reader.ValueSpan.Length));
                path.Advance(written);
            }
            else if (isType)
            {
                isBlob = value == JsonTokenType.String && reader.ValueTextEquals("blob"u8);
            }
            else
            {
                reader.Skip();
            }
        }

        return isBlob;
    }

    /// <summary>Builds the entry for a tree node when it is a Markdown blob under the source path.</summary>
    /// <param name="path">The node's path bytes, or an empty span when absent.</param>
    /// <param name="isBlob">Whether the node is a <c>blob</c>.</param>
    /// <param name="repo">Repository reference.</param>
    /// <param name="sourcePath">Source directory, with or without a trailing slash.</param>
    /// <param name="routeBase">Local route prefix without a trailing slash, or empty.</param>
    /// <param name="scratch">Reusable storage for composing URLs and routes.</param>
    /// <param name="entry">On success, the built entry.</param>
    /// <returns><see langword="true"/> when the node yielded an entry.</returns>
    private static bool TryBuildEntry(
        ReadOnlySpan<byte> path,
        bool isBlob,
        in GitHubRepoRef repo,
        ReadOnlySpan<byte> sourcePath,
        ReadOnlySpan<byte> routeBase,
        ArrayBufferWriter<byte> scratch,
        out RawDocumentEntry entry)
    {
        entry = default;
        if (!isBlob || path.IsEmpty || !EndsWithMarkdown(path))
        {
            return false;
        }

        if (!TryStripSourcePath(path, sourcePath, out var relative))
        {
            return false;
        }

        var url = GitHubUrls.RawFileUrl(in repo, path, scratch);
        entry = new(url, BuildRoute(relative, routeBase, scratch));
        return true;
    }

    /// <summary>Mounts a repository-relative Markdown path under the local route prefix.</summary>
    /// <param name="relative">Markdown path relative to the source root.</param>
    /// <param name="routeBase">Local route prefix, or empty for root-relative paths.</param>
    /// <param name="scratch">Reusable storage for the combined route.</param>
    /// <returns>The local route path.</returns>
    private static FilePath BuildRoute(ReadOnlySpan<byte> relative, ReadOnlySpan<byte> routeBase, ArrayBufferWriter<byte> scratch)
    {
        if (routeBase.IsEmpty)
        {
            return new(Encoding.UTF8.GetString(relative));
        }

        scratch.ResetWrittenCount();
        scratch.Write(routeBase);
        scratch.Write("/"u8);
        scratch.Write(relative);
        return new(Encoding.UTF8.GetString(scratch.WrittenSpan));
    }

    /// <summary>True when <paramref name="path"/> ends with the ASCII suffix <c>.md</c> (case-insensitive).</summary>
    /// <param name="path">Repository-relative path bytes.</param>
    /// <returns><see langword="true"/> for a Markdown file.</returns>
    private static bool EndsWithMarkdown(ReadOnlySpan<byte> path) =>
        path.Length >= MarkdownSuffixLength
        && AsciiByteHelpers.EqualsIgnoreAsciiCase(path[^MarkdownSuffixLength..], ".md"u8);

    /// <summary>Finds the path relative to the configured source directory.</summary>
    /// <param name="path">Repository-relative path.</param>
    /// <param name="sourcePath">Configured source directory.</param>
    /// <param name="relative">Relative path when the source directory matches.</param>
    /// <returns>Whether the file is under the source directory.</returns>
    private static bool TryStripSourcePath(ReadOnlySpan<byte> path, ReadOnlySpan<byte> sourcePath, out ReadOnlySpan<byte> relative)
    {
        relative = default;
        if (!path.StartsWith(sourcePath))
        {
            return false;
        }

        var suffix = path[sourcePath.Length..];
        if (sourcePath.IsEmpty || sourcePath[^1] == (byte)'/')
        {
            relative = suffix;
            return true;
        }

        if (!suffix.StartsWith("/"u8))
        {
            return false;
        }

        relative = suffix[1..];
        return true;
    }

    /// <summary>Normalizes the route-prefix to bytes without a trailing slash (empty stays empty).</summary>
    /// <param name="routePrefix">Configured route prefix.</param>
    /// <returns>The prefix bytes.</returns>
    private static ReadOnlySpan<byte> NormalizeRouteBase(ReadOnlySpan<byte> routePrefix)
    {
        if (routePrefix.IsEmpty)
        {
            return [];
        }

        return routePrefix[^1] == (byte)'/' ? routePrefix[..^1] : routePrefix;
    }
}
