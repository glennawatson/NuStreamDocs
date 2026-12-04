// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace NuStreamDocs.Common;

/// <summary>
/// Type-safe directory path wrapper. Pure path manipulation; never touches the filesystem until
/// an explicit method is called (<see cref="Exists"/>, <see cref="Create"/>, etc.). Implicitly
/// converts to and from <see cref="string"/>; supports Nuke-style joins with the <c>/</c> operator.
/// </summary>
/// <param name="Value">The underlying path string.</param>
[System.Diagnostics.DebuggerDisplay("DirectoryPath: {IsEmpty}")]
public readonly record struct DirectoryPath(string Value)
{
    /// <summary>Gets a value indicating whether this path is empty (uninitialized / placeholder).</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Value);

    /// <summary>Gets the file-system-style name (last segment).</summary>
    public string Name => string.IsNullOrEmpty(Value)
        ? string.Empty
        : new string(Path.GetFileName(Value.AsSpan().TrimEnd('/').TrimEnd('\\')));

    /// <summary>Gets the parent directory path.</summary>
    /// <remarks>Returns an empty <see cref="DirectoryPath"/> when the path has no parent (root or already empty).</remarks>
    public DirectoryPath Parent
    {
        get
        {
            if (IsEmpty)
            {
                return default;
            }

            var parent = Path.GetDirectoryName(Value);
            return string.IsNullOrEmpty(parent) ? default : new(parent);
        }
    }

    /// <summary>Implicitly unwraps to a plain <see cref="string"/> for BCL interop.</summary>
    /// <param name="path">Source path.</param>
    public static implicit operator string(in DirectoryPath path) => path.Value;

    /// <summary>Implicitly unwraps to a <see cref="ReadOnlySpan{Char}"/> for span-shaped APIs.</summary>
    /// <param name="path">Source path.</param>
    public static implicit operator ReadOnlySpan<char>(in DirectoryPath path) => path.Value.AsSpan();

    /// <summary>Implicitly wraps a <see cref="string"/> path so callers can pass string literals to APIs that take a <see cref="DirectoryPath"/>.</summary>
    /// <param name="value">Source path string; null becomes an empty <see cref="DirectoryPath"/>.</param>
    public static implicit operator DirectoryPath(string? value) => new(value ?? string.Empty);

    /// <summary>Joins <paramref name="path"/> and <paramref name="segment"/> with <see cref="Path.Combine(string, string)"/>.</summary>
    /// <param name="path">Source directory.</param>
    /// <param name="segment">Relative directory segment.</param>
    /// <returns>The combined directory path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DirectoryPath operator /(in DirectoryPath path, string segment) => path.Combine(segment);

    /// <summary>Joins <paramref name="path"/> and <paramref name="segment"/> as nested directories.</summary>
    /// <param name="path">Source directory.</param>
    /// <param name="segment">Nested directory.</param>
    /// <returns>The combined directory path.</returns>
    public static DirectoryPath operator /(in DirectoryPath path, in DirectoryPath segment) =>
        segment.IsEmpty ? path : path.Combine(segment.Value);

    /// <summary>Friendly named alias for the string→<see cref="DirectoryPath"/> implicit operator (CA2225).</summary>
    /// <param name="value">Source path string.</param>
    /// <returns>The wrapped path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DirectoryPath FromString(string? value) => value;

    /// <summary>Friendly named alias for the <see cref="DirectoryPath"/>→<see cref="string"/> implicit operator (CA2225).</summary>
    /// <param name="path">Source directory.</param>
    /// <returns>The underlying path string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string ToStringValue(in DirectoryPath path) => path;

    /// <summary>Friendly named alias for the <see cref="DirectoryPath"/>→<see cref="ReadOnlySpan{Char}"/> implicit operator (CA2225).</summary>
    /// <param name="path">Source directory.</param>
    /// <returns>The underlying path as a span.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ReadOnlySpan<char> ToReadOnlySpan(in DirectoryPath path) => path;

    /// <summary>Friendly named alias for the <c>/</c> string-segment operator (CA2225).</summary>
    /// <param name="left">Source directory.</param>
    /// <param name="right">Relative directory segment.</param>
    /// <returns>The combined directory path.</returns>
    public static DirectoryPath Divide(in DirectoryPath left, string right) => left / right;

    /// <summary>Friendly named alias for the <c>/</c> nested-directory operator (CA2225).</summary>
    /// <param name="left">Source directory.</param>
    /// <param name="right">Nested directory.</param>
    /// <returns>The combined directory path.</returns>
    public static DirectoryPath Divide(in DirectoryPath left, in DirectoryPath right) => left / right;

    /// <summary>Normalizes <paramref name="value"/> by replacing backslashes with forward slashes on non-Windows OSes.</summary>
    /// <param name="value">Source path.</param>
    /// <returns>Normalized path.</returns>
    /// <remarks>Minimal — does not lower-case, resolve relative segments, or touch the filesystem. Use <see cref="Path.GetFullPath(string)"/> for canonicalization.</remarks>
    public static string Normalize(string value) =>
        string.IsNullOrEmpty(value) ? string.Empty : value;

    /// <summary>Joins this directory with <paramref name="segment"/> via <see cref="Path.Combine(string, string)"/>.</summary>
    /// <param name="segment">Relative segment.</param>
    /// <returns>The combined directory path.</returns>
    public DirectoryPath Combine(string segment)
    {
        ArgumentException.ThrowIfNullOrEmpty(segment);
        return IsEmpty ? new(segment) : new(Path.Combine(Value, segment));
    }

    /// <summary>Returns a <see cref="FilePath"/> for <paramref name="fileName"/> inside this directory.</summary>
    /// <param name="fileName">File name (or relative path) within this directory.</param>
    /// <returns>The composed file path.</returns>
    public FilePath File(string fileName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        return IsEmpty ? new(fileName) : new(Path.Combine(Value, fileName));
    }

    /// <summary>
    /// URL-shaped sibling of <see cref="File(string)"/> that always joins with a forward
    /// slash regardless of the host OS. Use for synthetic-page paths the build pipeline
    /// treats as URL-relative — the OS-native <c>Path.Combine</c> would produce
    /// backslash-joined strings on Windows that break the cross-platform path-equality
    /// assumptions every downstream synthetic-page consumer (sink lookups, render-output
    /// mapping) makes.
    /// </summary>
    /// <param name="fileName"><see cref="UrlPath"/> identifying the file within this directory; URL-shaped (forward-slashed).</param>
    /// <returns>The composed file path with forward-slash separators.</returns>
    /// <exception cref="ArgumentException">Thrown when <c>fileName.IsEmpty</c>.</exception>
    public FilePath UrlJoin(in UrlPath fileName)
    {
        if (fileName.IsEmpty)
        {
            throw new ArgumentException("File name must be non-empty.", nameof(fileName));
        }

        return IsEmpty ? new(fileName.Value) : new($"{Value}/{fileName.Value}");
    }

    /// <summary>
    /// Returns <paramref name="absolute"/> rewritten relative to this directory, with
    /// forward slashes regardless of platform. Useful for plugins that synthesize pages
    /// and need the input-root-relative <see cref="FilePath"/> the build pipeline expects.
    /// </summary>
    /// <param name="absolute">Absolute (or rooted) file path under this directory.</param>
    /// <returns>The relative file path, or the original when this directory is empty.</returns>
    public FilePath Relative(in FilePath absolute)
    {
        if (absolute.IsEmpty || IsEmpty)
        {
            return absolute;
        }

        var relative = Path.GetRelativePath(Value, absolute.Value);
        return new(NormalizeRelativePath(relative, Path.DirectorySeparatorChar));
    }

    /// <summary>Returns <paramref name="absolute"/> rewritten relative to this directory.</summary>
    /// <param name="absolute">Absolute (or rooted) directory under this directory.</param>
    /// <returns>The relative directory path, or the original when this directory is empty.</returns>
    public DirectoryPath Relative(in DirectoryPath absolute)
    {
        if (absolute.IsEmpty || IsEmpty)
        {
            return absolute;
        }

        var relative = Path.GetRelativePath(Value, absolute.Value);
        return new(NormalizeRelativePath(relative, Path.DirectorySeparatorChar));
    }

    /// <summary>Determines if the directory exists or not.</summary>
    /// <returns>True if the directory exists; false otherwise.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Exists() => Directory.Exists(Value);

    /// <summary>Returns the underlying path as a <see cref="ReadOnlySpan{Char}"/> for span-based parsing.</summary>
    /// <returns>The path span; empty when the wrapper is default.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<char> AsSpan() => Value.AsSpan();

    /// <summary>Creates this directory and any missing intermediate directories.</summary>
    /// <returns>This path, for fluent chaining.</returns>
    public DirectoryPath Create()
    {
        if (!IsEmpty)
        {
            _ = Directory.CreateDirectory(Value);
        }

        return this;
    }

    /// <summary>Deletes the directory (must be empty).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Delete() => Directory.Delete(Value);

    /// <summary>Deletes the directory and, when <paramref name="recursive"/> is true, everything inside (clearing read-only attributes first).</summary>
    /// <param name="recursive">When true, deletes the entire subtree.</param>
    public void DeleteRecursive(bool recursive)
    {
        if (recursive && Directory.Exists(Value))
        {
            foreach (var entry in Directory.EnumerateFiles(Value, "*", SearchOption.AllDirectories))
            {
                System.IO.File.SetAttributes(entry, FileAttributes.Normal);
            }
        }

        Directory.Delete(Value, recursive);
    }

    /// <summary>Enumerates files at the top level of this directory.</summary>
    /// <returns>Matching file paths.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IEnumerable<FilePath> EnumerateFiles() => EnumerateFiles("*", SearchOption.TopDirectoryOnly);

    /// <summary>Enumerates files at the top level matching <paramref name="searchPattern"/>.</summary>
    /// <param name="searchPattern">Glob pattern (e.g. <c>*.md</c>).</param>
    /// <returns>Matching file paths.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IEnumerable<FilePath> EnumerateFiles(string searchPattern) =>
        EnumerateFiles(searchPattern, SearchOption.TopDirectoryOnly);

    /// <summary>Enumerates files inside this directory matching <paramref name="searchPattern"/>.</summary>
    /// <param name="searchPattern">Glob pattern (e.g. <c>*.md</c>).</param>
    /// <param name="searchOption">Top-level vs. recursive scan.</param>
    /// <returns>Matching file paths.</returns>
    public IEnumerable<FilePath> EnumerateFiles(string searchPattern, SearchOption searchOption)
    {
        return IsEmpty ? [] : Project(Directory.EnumerateFiles(Value, searchPattern, searchOption));

        static IEnumerable<FilePath> Project(IEnumerable<string> source)
        {
            foreach (var entry in source)
            {
                yield return new(entry);
            }
        }
    }

    /// <summary>Enumerates direct subdirectories.</summary>
    /// <returns>Matching directory paths.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IEnumerable<DirectoryPath> EnumerateDirectories() =>
        EnumerateDirectories("*", SearchOption.TopDirectoryOnly);

    /// <summary>Enumerates direct subdirectories matching <paramref name="searchPattern"/>.</summary>
    /// <param name="searchPattern">Glob pattern.</param>
    /// <returns>Matching directory paths.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IEnumerable<DirectoryPath> EnumerateDirectories(string searchPattern) =>
        EnumerateDirectories(searchPattern, SearchOption.TopDirectoryOnly);

    /// <summary>Enumerates subdirectories matching <paramref name="searchPattern"/>.</summary>
    /// <param name="searchPattern">Glob pattern.</param>
    /// <param name="searchOption">Top-level vs. recursive scan.</param>
    /// <returns>Matching directory paths.</returns>
    public IEnumerable<DirectoryPath> EnumerateDirectories(string searchPattern, SearchOption searchOption)
    {
        return IsEmpty ? [] : Project(Directory.EnumerateDirectories(Value, searchPattern, searchOption));

        static IEnumerable<DirectoryPath> Project(IEnumerable<string> source)
        {
            foreach (var entry in source)
            {
                yield return new(entry);
            }
        }
    }

    /// <inheritdoc/>
    public override string ToString() => Value ?? string.Empty;

    /// <summary>Converts native relative-path separators to forward slashes.</summary>
    /// <param name="relativePath">A relative file or directory path.</param>
    /// <param name="directorySeparator">The filesystem's native directory separator.</param>
    /// <returns>The same path with forward-slash separators.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ApiCompatString NormalizeRelativePath(ApiCompatString relativePath, char directorySeparator) =>
        directorySeparator is '/' ? relativePath : new(relativePath.ToStringValue().Replace('\\', '/'));
}
