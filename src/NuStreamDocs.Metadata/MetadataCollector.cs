// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Metadata;

/// <summary>Builds a <see cref="MetadataRegistry"/> by walking the input root and reading directory-level and per-page sidecar metadata files.</summary>
internal static class MetadataCollector
{
    /// <summary>Initial ancestor capacity.</summary>
    private const int InitialAncestorCapacity = 8;

    /// <summary>Initial frontmatter capacity.</summary>
    private const int InitialFrontmatterCapacity = 256;

    /// <summary>Markdown extension recognized by the walk.</summary>
    private const string MarkdownExtension = ".md";

    /// <summary>Builds a registry for <paramref name="inputRoot"/> using <paramref name="options"/>.</summary>
    /// <param name="inputRoot">Absolute docs root.</param>
    /// <param name="options">Metadata options.</param>
    /// <param name="cancellationToken">Cancellation for the directory walk.</param>
    /// <returns>A populated registry; <see cref="MetadataRegistry.Empty"/> when no metadata files were found.</returns>
    internal static MetadataRegistry Build(in DirectoryPath inputRoot, in MetadataOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!inputRoot.Exists())
        {
            return MetadataRegistry.Empty;
        }

        var (directoryFile, sidecarSuffix) = options;
        var directoryStack = ReadDirectoryFiles(inputRoot, directoryFile, cancellationToken);

        Dictionary<string, byte[]> byPath = [with(StringComparer.OrdinalIgnoreCase)];
        Walk(inputRoot, inputRoot, directoryStack, sidecarSuffix, byPath, cancellationToken);
        return byPath.Count is 0 ? MetadataRegistry.Empty : new(byPath);
    }

    /// <summary>Reads every <paramref name="directoryFile"/> beneath <paramref name="inputRoot"/> into a directory-path keyed dictionary.</summary>
    /// <param name="inputRoot">Absolute docs root.</param>
    /// <param name="directoryFile">Directory-metadata filename.</param>
    /// <param name="cancellationToken">Cancellation for directory metadata reads.</param>
    /// <returns>Absolute directory path to file bytes.</returns>
    private static Dictionary<string, byte[]> ReadDirectoryFiles(in DirectoryPath inputRoot, in PathSegment directoryFile, CancellationToken cancellationToken)
    {
        Dictionary<string, byte[]> result = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var absolutePath in Directory.EnumerateFiles(inputRoot.Value, directoryFile.Value, SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            FilePath path = absolutePath;
            result[path.Directory.Value] = File.ReadAllBytes(path.Value);
        }

        return result;
    }

    /// <summary>Recursively walks <paramref name="directory"/> and records merged metadata for every <c>.md</c> page.</summary>
    /// <param name="root">Absolute docs root.</param>
    /// <param name="directory">Directory being walked.</param>
    /// <param name="directoryStack">Directory-metadata files keyed by absolute directory.</param>
    /// <param name="sidecarSuffix">Per-page sidecar suffix.</param>
    /// <param name="byPath">Accumulator keyed by forward-slash relative path.</param>
    /// <param name="cancellationToken">Cancellation for directory traversal and sidecar reads.</param>
    private static void Walk(
        in DirectoryPath root,
        in DirectoryPath directory,
        Dictionary<string, byte[]> directoryStack,
        ApiCompatString sidecarSuffix,
        Dictionary<string, byte[]> byPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var inheritedChain = CollectInheritedChain(root, directory, directoryStack);
        var files = Directory.GetFiles(directory.Value, $"*{MarkdownExtension}", SearchOption.TopDirectoryOnly);
        for (var i = 0; i < files.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FilePath file = files[i];
            FilePath relative = Path.GetRelativePath(root.Value, file.Value).Replace('\\', '/');
            FilePath sidecarPath = file.Value + sidecarSuffix.Value;
            var sidecarBytes = sidecarPath.Exists() ? File.ReadAllBytes(sidecarPath.Value) : [];

            var merged = MergeChain(inheritedChain, sidecarBytes, cancellationToken);
            if (merged.Length is 0)
            {
                continue;
            }

            byPath[relative.Value] = merged;
        }

        var subdirectories = Directory.GetDirectories(directory.Value);
        for (var i = 0; i < subdirectories.Length; i++)
        {
            Walk(root, subdirectories[i], directoryStack, sidecarSuffix, byPath, cancellationToken);
        }
    }

    /// <summary>Builds the inheritance chain for <paramref name="directory"/>; root-most first, current directory last.</summary>
    /// <param name="root">Absolute docs root.</param>
    /// <param name="directory">Directory whose chain to assemble.</param>
    /// <param name="directoryStack">All directory-metadata files.</param>
    /// <returns>Bytes per ancestor in inheritance order; closer ancestors win.</returns>
    private static byte[][] CollectInheritedChain(
        in DirectoryPath root,
        in DirectoryPath directory,
        Dictionary<string, byte[]> directoryStack)
    {
        List<byte[]> chain = [with(InitialAncestorCapacity)];
        var cursor = directory;
        while (true)
        {
            if (directoryStack.TryGetValue(cursor.Value, out var bytes))
            {
                chain.Add(bytes);
            }

            if (string.Equals(cursor.Value, root.Value, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var parent = cursor.Parent;
            if (parent.IsEmpty)
            {
                break;
            }

            cursor = parent;
        }

        chain.Reverse();
        return [.. chain];
    }

    /// <summary>Merges <paramref name="chain"/> and <paramref name="sidecar"/> into a deduplicated YAML body; closer-to-page sources win.</summary>
    /// <param name="chain">Ancestor-first chain of directory-metadata bytes.</param>
    /// <param name="sidecar">Sidecar bytes; may be empty.</param>
    /// <param name="cancellationToken">Cancellation for merging inheritance sources.</param>
    /// <returns>Merged YAML body bytes without surrounding <c>---</c>; empty when nothing to inject.</returns>
    private static byte[] MergeChain(byte[][] chain, byte[] sidecar, CancellationToken cancellationToken)
    {
        if (chain.Length is 0 && sidecar.Length is 0)
        {
            return [];
        }

        using var rental = PageBuilderPool.Rent(InitialFrontmatterCapacity);
        var sink = rental.Writer;
        HashSet<byte[]> seen = [with(ByteArrayComparer.Instance)];
        var seenLookup = seen.AsUtf8Lookup();

        // Iterate from highest-priority (sidecar, then closest ancestor) to
        // lowest. First-write-wins keeps the highest-priority value.
        if (sidecar.Length > 0)
        {
            AppendFreshKeys(sidecar, seen, seenLookup, sink, cancellationToken);
        }

        for (var i = chain.Length - 1; i >= 0; i--)
        {
            AppendFreshKeys(chain[i], seen, seenLookup, sink, cancellationToken);
        }

        return sink.WrittenCount is 0 ? [] : [.. sink.WrittenSpan];
    }

    /// <summary>Appends every top-level key from <paramref name="source"/> to <paramref name="sink"/> that hasn't already been seen.</summary>
    /// <param name="source">Source YAML bytes.</param>
    /// <param name="seen">Set of keys already written; updated in place.</param>
    /// <param name="seenLookup">Span-keyed alternate lookup over <paramref name="seen"/>.</param>
    /// <param name="sink">Output sink.</param>
    /// <param name="cancellationToken">Cancellation for reading the source YAML.</param>
    private static void AppendFreshKeys(
        ReadOnlySpan<byte> source,
        HashSet<byte[]> seen,
        in HashSet<byte[]>.AlternateLookup<ReadOnlySpan<byte>> seenLookup,
        ArrayBufferWriter<byte> sink,
        CancellationToken cancellationToken)
    {
        var cursor = 0;
        while (cursor < source.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lineStart = cursor;
            var lineEnd = Utf8LineSpan.LfLineEnd(source, cursor);
            var line = source[lineStart..lineEnd];

            if (!YamlByteScanner.IsTopLevelKey(line))
            {
                cursor = lineEnd;
                continue;
            }

            var key = YamlByteScanner.KeyOf(line);
            if (seenLookup.Contains(key))
            {
                cursor = YamlByteScanner.AdvancePastValue(source, lineEnd);
                continue;
            }

            _ = seen.Add(key.ToArray());
            var valueEnd = YamlByteScanner.AdvancePastValue(source, lineEnd);
            var block = source[lineStart..valueEnd];
            if (sink.WrittenSpan is [.., not (byte)'\n'])
            {
                // Separate keys when the preceding metadata file ends without a newline.
                sink.Write("\n"u8);
            }

            sink.Write(block);
            cursor = valueEnd;
        }
    }
}
