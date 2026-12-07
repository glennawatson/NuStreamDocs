// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using SourceDocParser;
using SourceDocParser.Model;

namespace NuStreamDocs.CSharpApiGenerator;

/// <summary><see cref="IAssemblySource"/> over a fixed set of pre-built local assemblies.</summary>
/// <param name="Tfm">Target framework moniker stamped onto every walked type.</param>
/// <param name="AssemblyPaths">Absolute paths to the <c>.dll</c> files to walk.</param>
/// <param name="FallbackSearchPaths">Additional directories scanned for transitive references.</param>
internal sealed record LocalAssemblySource(
    ApiCompatString Tfm,
    FilePath[] AssemblyPaths,
    DirectoryPath[] FallbackSearchPaths) : IAssemblySource
{
    /// <summary>Buffer for PE header reads during a fallback assembly probe.</summary>
    private const int PeProbeBufferSize = 512;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IAsyncEnumerable<AssemblyGroup> DiscoverAsync() => DiscoverAsync(CancellationToken.None);

    /// <inheritdoc/>
    public async IAsyncEnumerable<AssemblyGroup> DiscoverAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var fallback = BuildFallbackIndex(cancellationToken);
        yield return new(Tfm, ToStringArray(AssemblyPaths), fallback);
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Adds managed assemblies from a directory; the first directory wins on duplicate filenames.</summary>
    /// <param name="index">Destination index, keyed by filename.</param>
    /// <param name="directory">Directory to scan.</param>
    /// <param name="cancellationToken">Cancellation requested during enumeration.</param>
    private static void AddDllsFromDirectory(Dictionary<string, string> index, in DirectoryPath directory, CancellationToken cancellationToken)
    {
        if (!directory.Exists())
        {
            return;
        }

        var names = index.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var path in Directory.EnumerateFiles(directory.Value, "*.dll"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path.AsSpan());
            if (names.ContainsKey(name) || !HasManagedMetadata(path))
            {
                continue;
            }

            _ = names.TryAdd(name, path);
        }
    }

    /// <summary>Scans a directory once per discovery, keeping the common one-directory case out of the set.</summary>
    /// <param name="index">Destination index.</param>
    /// <param name="directory">Directory to scan.</param>
    /// <param name="first">First nonempty directory seen.</param>
    /// <param name="otherDirectories">Additional directories seen, if any.</param>
    /// <param name="cancellationToken">Cancellation requested during discovery.</param>
    private static void ScanOnce(
        Dictionary<string, string> index,
        in DirectoryPath directory,
        ref DirectoryPath first,
        ref HashSet<DirectoryPath>? otherDirectories,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (directory.IsEmpty || directory == first)
        {
            return;
        }

        if (first.IsEmpty)
        {
            first = directory;
        }
        else
        {
            otherDirectories ??= [];
            if (!otherDirectories.Add(directory))
            {
                return;
            }
        }

        AddDllsFromDirectory(index, directory, cancellationToken);
    }

    /// <summary>Determines whether a local DLL can supply assembly metadata.</summary>
    /// <param name="path">Candidate assembly file.</param>
    /// <returns>True when the file contains a managed assembly manifest.</returns>
    private static bool HasManagedMetadata(in FilePath path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, PeProbeBufferSize);
        try
        {
            using var reader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            return reader.HasMetadata && reader.GetMetadataReader().IsAssembly;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>Materializes a <see cref="FilePath"/> array as a plain <c>string[]</c>.</summary>
    /// <param name="paths">Source paths.</param>
    /// <returns>String view; empty when input is empty.</returns>
    private static string[] ToStringArray(FilePath[] paths)
    {
        if (paths.Length is 0)
        {
            return [];
        }

        var result = new string[paths.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            result[i] = paths[i].Value;
        }

        return result;
    }

    /// <summary>Builds a filename to absolute-path index for the resolver fallback.</summary>
    /// <param name="cancellationToken">Cancellation requested during discovery.</param>
    /// <returns>A case-insensitive lookup keyed by filename.</returns>
    private Dictionary<string, string> BuildFallbackIndex(CancellationToken cancellationToken)
    {
        Dictionary<string, string> index = [with(StringComparer.OrdinalIgnoreCase)];
        DirectoryPath firstDirectory = default;
        HashSet<DirectoryPath>? otherDirectories = null;
        for (var i = 0; i < AssemblyPaths.Length; i++)
        {
            ScanOnce(index, AssemblyPaths[i].Directory, ref firstDirectory, ref otherDirectories, cancellationToken);
        }

        for (var i = 0; i < FallbackSearchPaths.Length; i++)
        {
            ScanOnce(index, FallbackSearchPaths[i], ref firstDirectory, ref otherDirectories, cancellationToken);
        }

        return index;
    }
}
