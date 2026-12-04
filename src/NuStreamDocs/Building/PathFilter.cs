// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using Microsoft.Extensions.FileSystemGlobbing;
using NuStreamDocs.Common;

namespace NuStreamDocs.Building;

/// <summary>
/// Include/exclude glob filter applied during page discovery. Globs are forward-slashed,
/// docs-root-relative, and follow gitignore-style double-star semantics. With no includes
/// configured, every path passes (only excludes apply).
/// </summary>
[System.Diagnostics.DebuggerDisplay("PathFilter: {HasRules}")]
public sealed class PathFilter
{
    /// <summary>Glob suffix covering files below a literal directory.</summary>
    private const string RecursiveFolderSuffix = "/**";

    /// <summary>Characters accepted by the literal single-directory shortcut.</summary>
    private static readonly SearchValues<char> LiteralFolderCharacters =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-");

    /// <summary>The configured matcher.</summary>
    private readonly Matcher _matcher;

    /// <summary>The sole included directory for the shortcut, or empty if matching requires the configured glob engine.</summary>
    private readonly PathSegment _recursiveFolder;

    /// <summary>Initializes a new instance of the <see cref="PathFilter"/> class.</summary>
    /// <param name="includes">Globs whose matches are kept; null or empty means "everything".</param>
    /// <param name="excludes">Globs whose matches are dropped; empty means "nothing dropped".</param>
    public PathFilter(GlobPattern[]? includes, GlobPattern[] excludes)
    {
        Matcher matcher = new(StringComparison.Ordinal);
        var includedPatterns = includes.AsSpan();
        var hasIncludes = includedPatterns is [_, ..];
        if (hasIncludes)
        {
            for (var i = 0; i < includedPatterns.Length; i++)
            {
                _ = matcher.AddInclude(includedPatterns[i].Value);
            }
        }
        else
        {
            // "**/*" stands in as "everything under the root".
            _ = matcher.AddInclude("**/*");
        }

        for (var i = 0; i < excludes.Length; i++)
        {
            _ = matcher.AddExclude(excludes[i].Value);
        }

        _matcher = matcher;
        HasRules = hasIncludes || excludes.Length is not 0;
        _recursiveFolder = includedPatterns is [var pattern] && excludes is [] ? GetRecursiveFolder(pattern) : default;
    }

    /// <summary>Gets a permissive filter that keeps every path.</summary>
    public static PathFilter Empty { get; } = new([], []);

    /// <summary>Gets a value indicating whether any glob has been configured. When false, callers may skip the matcher entirely.</summary>
    public bool HasRules { get; }

    /// <summary>Tests whether <paramref name="relativePath"/> survives the filter.</summary>
    /// <param name="relativePath">Forward-slashed path relative to the docs root.</param>
    /// <returns>True when the path is kept by the configured globs.</returns>
    public bool Matches(in FilePath relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath.Value);
        return _matcher.Match(relativePath.Value).HasMatches;
    }

    /// <summary>Matches a file found by the filesystem relative to the documentation root.</summary>
    /// <param name="relativePath">A normalized relative file path with native directory separators.</param>
    /// <returns>True when the file is included.</returns>
    internal bool MatchesEnumeratedPath(ReadOnlySpan<char> relativePath)
    {
        if (!_recursiveFolder.IsEmpty)
        {
            var separator = relativePath.IndexOf(Path.DirectorySeparatorChar);
            if (separator < 0)
            {
                return false;
            }

            var folder = relativePath[..separator];
            if (!folder.ContainsAnyExcept(LiteralFolderCharacters))
            {
                return folder.SequenceEqual(_recursiveFolder.Value.AsSpan());
            }
        }

        return Matches(relativePath.ToString().Replace(Path.DirectorySeparatorChar, '/'));
    }

    /// <summary>Recognizes a single literal directory followed by the recursive glob suffix.</summary>
    /// <param name="pattern">The only include rule.</param>
    /// <returns>The literal directory, or an empty segment for other glob shapes.</returns>
    private static PathSegment GetRecursiveFolder(in GlobPattern pattern)
    {
        var glob = pattern.Value.AsSpan();
        if (glob.Length <= RecursiveFolderSuffix.Length || !glob.EndsWith(RecursiveFolderSuffix, StringComparison.Ordinal))
        {
            return default;
        }

        var folder = glob[..^RecursiveFolderSuffix.Length];
        return folder.ContainsAnyExcept(LiteralFolderCharacters) ? default : folder.ToString();
    }
}
