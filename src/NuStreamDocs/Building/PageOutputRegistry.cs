// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Logging;

namespace NuStreamDocs.Building;

/// <summary>Reserves each page output during discovery and warns when another page would replace it.</summary>
internal sealed class PageOutputRegistry
{
    /// <summary>Initial number of pages expected in a small documentation site.</summary>
    private const int InitialCapacity = 32;

    /// <summary>Source page reserved for each output path.</summary>
    private readonly Dictionary<FilePath, RegisteredPage> _pages;

    /// <summary>Initializes a new instance of the <see cref="PageOutputRegistry"/> class.</summary>
    /// <param name="outputRoot">Existing output directory whose filesystem determines path casing.</param>
    internal PageOutputRegistry(in DirectoryPath outputRoot) =>
        _pages = [with(InitialCapacity, new OutputPathComparer(FileSystemPathComparison.GetComparer(outputRoot)))];

    /// <summary>Gets path equality for this build's output filesystem.</summary>
    internal IEqualityComparer<FilePath> Comparer => _pages.Comparer;

    /// <summary>Returns the rendered file paths owned by accepted pages.</summary>
    /// <param name="outputRoot">Root against which output paths are recorded.</param>
    /// <returns>Output-relative paths for the current build.</returns>
    internal FilePath[] GetOutputPaths(in DirectoryPath outputRoot)
    {
        var paths = new FilePath[_pages.Count];
        var index = 0;
        foreach (var page in _pages.Values)
        {
            paths[index] = outputRoot.Relative(page.OutputPath);
            index++;
        }

        return paths;
    }

    /// <summary>Accepts a publishable page only when its output has not been reserved.</summary>
    /// <param name="item">Page discovered before dispatch to a rendering worker.</param>
    /// <param name="shell">Build options and diagnostics.</param>
    /// <param name="outputPath">Destination reserved for the worker when registration succeeds.</param>
    /// <param name="explicitOutput">Validated physical destination for a page with a distinct escaped URL.</param>
    /// <returns>Whether the page should enter the rendering pipeline.</returns>
    internal bool TryRegister(in PageWorkItem item, in BuildPhaseShell shell, out FilePath outputPath, FilePath explicitOutput = default)
    {
        if (!shell.Options.IncludeDrafts && (item.Flags & PageFlags.Draft) != 0)
        {
            outputPath = default;
            return false;
        }

        outputPath = explicitOutput.IsEmpty
            ? BuildPipelinePageProcessor.OutputPathFor(shell.OutputRoot, item.RelativePath, shell.Options.UseDirectoryUrls)
            : shell.OutputRoot.File(explicitOutput.Value);
        FilePath key = Path.GetFullPath(GetCollisionPath(item.RelativePath, outputPath, shell));
        if (_pages.TryAdd(key, new(item.RelativePath, outputPath, item.InMemorySource is not null)))
        {
            return true;
        }

        var existing = _pages[key];
        if (item.InMemorySource is not null)
        {
            BuildPipelineLoggingHelper.LogGeneratedPageConflict(shell.Log, item.RelativePath, existing.RelativePath, existing.OutputPath);
            return false;
        }

        if (existing.IsGenerated)
        {
            BuildPipelineLoggingHelper.LogSourcePageIgnoredForGeneratedPage(shell.Log, item.RelativePath, existing.RelativePath, existing.OutputPath);
            return false;
        }

        BuildPipelineLoggingHelper.LogSourcePageConflict(shell.Log, item.RelativePath, existing.RelativePath, existing.OutputPath);
        return false;
    }

    /// <summary>Flat index pages keep their original output casing but reserve a canonical index name.</summary>
    /// <param name="source">Source-relative page name.</param>
    /// <param name="output">Destination of the page.</param>
    /// <param name="shell">Build roots and URL policy.</param>
    /// <returns>The path used to detect conflicting owners.</returns>
    private static FilePath GetCollisionPath(in FilePath source, in FilePath output, in BuildPhaseShell shell)
    {
        var path = source.AsSpan();
        if (shell.Options.UseDirectoryUrls || !path.EndsWith("index.md", StringComparison.OrdinalIgnoreCase))
        {
            return output;
        }

        var lastSeparator = path.LastIndexOfAny('/', '\\');
        return path[(lastSeparator + 1)..].Length == "index.md".Length && !Path.GetFileName(output.AsSpan()).SequenceEqual("index.html")
            ? OutputPathBuilder.ForDirectoryUrls(shell.OutputRoot, source)
            : output;
    }

    /// <summary>The page whose content owns an output destination.</summary>
    /// <param name="RelativePath">Source-relative page name.</param>
    /// <param name="OutputPath">Selected output file.</param>
    /// <param name="IsGenerated">Whether a plugin supplied the page content.</param>
    private readonly record struct RegisteredPage(FilePath RelativePath, FilePath OutputPath, bool IsGenerated);

    /// <summary>Compares outputs using the cached filesystem casing policy.</summary>
    /// <param name="comparer">Comparison policy determined for this build's output directory.</param>
    private sealed class OutputPathComparer(StringComparer comparer) : IEqualityComparer<FilePath>
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Equals(FilePath x, FilePath y) => comparer.Equals(x.Value, y.Value);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetHashCode(FilePath obj) => comparer.GetHashCode(obj.Value);
    }
}
