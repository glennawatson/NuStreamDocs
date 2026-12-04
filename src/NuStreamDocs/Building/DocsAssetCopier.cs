// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Building;

/// <summary>Copies non-markdown content (images, fonts, vendor JS/CSS, downloadable files) from the docs input root into the site output root.</summary>
internal static class DocsAssetCopier
{
    /// <summary>Markdown extension; pages are emitted by the render pipeline so we skip them here.</summary>
    private const string MarkdownExtension = ".md";

    /// <summary>Walks <paramref name="inputRoot"/> and copies every non-page file to the matching path under <paramref name="outputRoot"/>.</summary>
    /// <param name="inputRoot">Absolute docs input root.</param>
    /// <param name="outputRoot">Absolute site output root.</param>
    /// <param name="filter">Path filter from the build options; honors the same include/exclude globs that govern page discovery.</param>
    /// <returns>Number of files copied.</returns>
    internal static int Copy(in DirectoryPath inputRoot, in DirectoryPath outputRoot, PathFilter filter)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputRoot.Value);
        ArgumentException.ThrowIfNullOrEmpty(outputRoot.Value);

        if (!inputRoot.Exists())
        {
            return 0;
        }

        var copied = 0;
        var rootLength = inputRoot.Value.Length + (Path.EndsInDirectorySeparator(inputRoot.Value) ? 0 : 1);
        var sourceFiles = Directory.GetFiles(inputRoot.Value, "*", SearchOption.AllDirectories);
        for (var i = 0; i < sourceFiles.Length; i++)
        {
            var sourcePath = sourceFiles[i];
            var relative = sourcePath.AsSpan(rootLength);
            if (IsHiddenPath(relative) || Path.GetExtension(relative).Equals(MarkdownExtension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (filter.HasRules && !filter.MatchesEnumeratedPath(relative))
            {
                continue;
            }

            var destPath = Path.Join(outputRoot.Value.AsSpan(), relative);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

            // Kernel-level copy (CopyFile / copy_file_range) — same primitive the privacy
            // downloader uses for cache → output materialization.
            File.Copy(sourcePath, destPath, true);
            copied++;
        }

        return copied;
    }

    /// <summary>Checks whether any component of the relative path begins with a dot.</summary>
    /// <param name="relative">Input-relative path.</param>
    /// <returns>True for hidden paths.</returns>
    private static bool IsHiddenPath(ReadOnlySpan<char> relative)
    {
        if (relative.StartsWith(".", StringComparison.Ordinal))
        {
            return true;
        }

        for (var i = 1; i < relative.Length; i++)
        {
            if (relative[i] is '.' && relative[i - 1] is '/' or '\\')
            {
                return true;
            }
        }

        return false;
    }
}
