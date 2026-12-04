// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;
using NuStreamDocs.Common;

namespace NuStreamDocs.Fonts;

/// <summary>Resolves a face from font files already present in the build's input directory, matched by glob.</summary>
public sealed class LocalFontProvider : IFontProvider
{
    /// <summary>Shared instance.</summary>
    public static readonly LocalFontProvider Instance = new();

    /// <summary>Normal font weight when no weight was requested.</summary>
    private const int NormalWeight = 400;

    /// <summary>Initializes a new instance of the <see cref="LocalFontProvider"/> class.</summary>
    private LocalFontProvider()
    {
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask<FontResource[]> ResolveAsync(
        FontFace face,
        byte[][] requestedSubsets,
        FontDownloadCache cache,
        DirectoryPath inputRoot,
        bool[]? subsetUsage,
        CancellationToken cancellationToken) =>
        ResolveMatchesAsync(face, inputRoot, MatchFiles, cancellationToken);

    /// <summary>Reads the currently available files from a glob result.</summary>
    /// <param name="face">Declared font face.</param>
    /// <param name="inputRoot">Directory holding the font files.</param>
    /// <param name="match">Locates the files matched by the face's glob patterns.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved font resources.</returns>
    /// <exception cref="FontDownloadException">No matching files could be read.</exception>
    internal static async ValueTask<FontResource[]> ResolveMatchesAsync(
        FontFace face,
        DirectoryPath inputRoot,
        Func<FontFace, DirectoryPath, IEnumerable<FilePatternMatch>> match,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputRoot.Value);
        var matches = match(face, inputRoot);
        var defaultWeight = face.Weights is [var first, ..] ? first : NormalWeight;
        var defaultStyle = face.Styles is [var firstStyle, ..] ? firstStyle : FontStyle.Normal;
        List<FontResource> resources = [];
        foreach (var file in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FilePath fullPath = Path.Combine(inputRoot.Value, file.Path);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var style = file.Path.Contains("italic", StringComparison.OrdinalIgnoreCase)
                ? FontStyle.Italic
                : defaultStyle;
            resources.Add(
                new(
                    (byte[])face.FamilyBytes.Clone(),
                    defaultWeight,
                    style,
                    [],
                    bytes,
                    (ApiCompatString)fullPath.Value));
        }

        if (resources.Count is 0)
        {
            throw new FontDownloadException(
                StringCompose.Concat(
                    "No local font files matched for family ",
                    Encoding.UTF8.GetString(face.FamilyBytes),
                    " under ",
                    inputRoot.Value));
        }

        return [.. resources];
    }

    /// <summary>Finds the font files under the build input root.</summary>
    /// <param name="face">Font face with configured globs.</param>
    /// <param name="inputRoot">Directory containing the files.</param>
    /// <returns>Files matching any of the configured globs.</returns>
    private static IEnumerable<FilePatternMatch> MatchFiles(FontFace face, DirectoryPath inputRoot)
    {
        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        for (var i = 0; i < face.LocalSrc.Length; i++)
        {
            _ = matcher.AddInclude(face.LocalSrc[i].Value);
        }

        return matcher.Execute(new DirectoryInfoWrapper(new(inputRoot.Value))).Files;
    }
}
