// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection.PortableExecutable;
using CsCheck;
using NuStreamDocs.Common;
using SourceDocParser.Model;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Branch-coverage tests for LocalAssemblySource.BuildFallbackIndex.</summary>
public class LocalAssemblySourceTests
{
    /// <summary>Assembly File Name used by the test cases.</summary>
    private const string AssemblyFileName = "A.dll";

    /// <summary>Target Framework used by the test cases.</summary>
    private const string TargetFramework = "net10.0";

    /// <summary>Duplicate File Name used by the test cases.</summary>
    private const string DuplicateFileName = "Dup.dll";

    /// <summary>Managed test assembly copied into local fallback fixtures.</summary>
    private const string ManagedPayload = "NuStreamDocs.CSharpApiGenerator.dll";

    /// <summary>CLR data directory offset in a PE32 optional header.</summary>
    private const int Pe32ClrDirectoryOffset = 208;

    /// <summary>CLR data directory offset in a PE32+ optional header.</summary>
    private const int Pe32PlusClrDirectoryOffset = 224;

    /// <summary>Size of the CLR data directory's address and length fields.</summary>
    private const int ClrDirectorySize = 2 * sizeof(uint);

    /// <summary>The fallback index includes dlls next to every supplied assembly path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IndexCoversAssemblyDirectories()
    {
        using TempDir dir = new();
        var asmA = await Touch(dir.Root, AssemblyFileName);
        await Touch(dir.Root, "Sibling.dll");
        LocalAssemblySource src = new(TargetFramework, [asmA], []);
        var group = await FirstGroup(src);
        await Assert.That(group.FallbackIndex).ContainsKey(AssemblyFileName);
        await Assert.That(group.FallbackIndex).ContainsKey("Sibling.dll");
    }

    /// <summary>Empty directory components are tolerated (no crash).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyDirectoryComponentSkipped()
    {
        LocalAssemblySource src = new(TargetFramework, ["bare.dll"], []);
        var group = await FirstGroup(src);
        await Assert.That(group.FallbackIndex.Count).IsEqualTo(0);
    }

    /// <summary>Fallback search paths add their dlls to the index.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FallbackSearchPathsAdded()
    {
        using TempDir asmDir = new();
        using TempDir fallbackDir = new();
        var asmA = await Touch(asmDir.Root, AssemblyFileName);
        await Touch(fallbackDir.Root, "Fallback.dll");
        LocalAssemblySource src = new(TargetFramework, [asmA], [fallbackDir.Root]);
        var group = await FirstGroup(src);
        await Assert.That(group.FallbackIndex).ContainsKey("Fallback.dll");
    }

    /// <summary>Native or invalid DLL files do not become metadata references.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FallbackExcludesFilesWithoutManagedMetadata()
    {
        using TempDir directory = new();
        var assembly = await Touch(directory.Root, AssemblyFileName);
        await File.WriteAllTextAsync(Path.Combine(directory.Root, "Native.dll"), "native payload");
        LocalAssemblySource source = new(TargetFramework, [assembly], []);

        var group = await FirstGroup(source);

        await Assert.That(group.FallbackIndex).ContainsKey(AssemblyFileName);
        await Assert.That(group.FallbackIndex.ContainsKey("Native.dll")).IsFalse();
    }

    /// <summary>Excludes a valid PE with no CLR header, even when discovery stops after the first group.</summary>
    /// <param name="cancellationToken">Token that cancels discovery and fixture I/O.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_ValidPeWithoutClrHeader_ExcludesTheFile(CancellationToken cancellationToken)
    {
        using TempDir directory = new();
        const string HeaderOnlyFile = "HeaderOnly.dll";
        var assembly = await Touch(directory.Root, AssemblyFileName);
        var bytes = await File.ReadAllBytesAsync(assembly, cancellationToken);
        using (var original = new PEReader(new MemoryStream(bytes, false)))
        {
            var headers = original.PEHeaders;
            var offset = headers.PEHeader?.Magic is PEMagic.PE32 ? Pe32ClrDirectoryOffset : Pe32PlusClrDirectoryOffset;

            // Leave the PE header valid while omitting the CLR directory's address and length.
            bytes.AsSpan(headers.PEHeaderStartOffset + offset, ClrDirectorySize).Clear();
        }

        var headerOnly = Path.Combine(directory.Root, HeaderOnlyFile);
        await File.WriteAllBytesAsync(headerOnly, bytes, cancellationToken);
        using var reader = new PEReader(File.OpenRead(headerOnly));
        await Assert.That(reader.HasMetadata).IsFalse();

        LocalAssemblySource source = new(TargetFramework, [assembly], []);
        using var discovery = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var enumeration = new CancellationTokenSource();
        await using var groups = source.DiscoverAsync(discovery.Token).GetAsyncEnumerator(enumeration.Token);
        await Assert.That(await groups.MoveNextAsync()).IsTrue();
        await Assert.That(groups.Current.FallbackIndex).ContainsKey(AssemblyFileName);
        await Assert.That(groups.Current.FallbackIndex.ContainsKey(HeaderOnlyFile)).IsFalse();
    }

    /// <summary>Cancellation from the consumer reaches the local discovery operation.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_CanceledConsumer_StopsBeforeYield()
    {
        using var discovery = new CancellationTokenSource();
        using var enumeration = new CancellationTokenSource();
        LocalAssemblySource source = new(TargetFramework, [], []);
        await enumeration.CancelAsync();
        await using var groups = source.DiscoverAsync(discovery.Token).GetAsyncEnumerator(enumeration.Token);

        await Assert.That(async () => await groups.MoveNextAsync()).Throws<OperationCanceledException>();
    }

    /// <summary>A non-existent fallback search path is silently skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NonexistentSearchPathSkipped()
    {
        using TempDir asmDir = new();
        var asmA = await Touch(asmDir.Root, AssemblyFileName);
        LocalAssemblySource src = new(TargetFramework, [asmA], [$"/does-not-exist-{Guid.NewGuid():N}"]);
        var group = await FirstGroup(src);
        await Assert.That(group.FallbackIndex).ContainsKey(AssemblyFileName);
    }

    /// <summary>The first directory wins on duplicate filenames.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DuplicateFilenameFirstWins()
    {
        using TempDir asmDir = new();
        using TempDir fallbackDir = new();
        var winner = await Touch(asmDir.Root, DuplicateFileName);
        await Touch(fallbackDir.Root, DuplicateFileName);
        await Touch(asmDir.Root, "Asm.dll");
        LocalAssemblySource src = new(TargetFramework, [Path.Combine(asmDir.Root, "Asm.dll")], [fallbackDir.Root]);
        var group = await FirstGroup(src);
        await Assert.That(group.FallbackIndex[DuplicateFileName]).IsEqualTo(winner);
    }

    /// <summary>Repeated directories preserve input order and the first managed candidate for each name.</summary>
    /// <param name="cancellationToken">Cancels the generated fixture and discovery.</param>
    /// <returns>The asynchronous property check.</returns>
    [Test]
    public Task GeneratedFallbackIndexKeepsFirstManagedCandidate(CancellationToken cancellationToken)
    {
        const int Candidates = 6;
        const int Samples = 16;
        const string Seed = "0000007mYRGG";
        return Gen.Bool.Array[Candidates].SampleAsync(
            flags => CheckGeneratedIndexAsync(flags, cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);
    }

    /// <summary>Compares three overlapping directories to a model built from fixture declarations.</summary>
    /// <param name="managed">Whether each candidate contains managed assembly metadata.</param>
    /// <param name="cancellationToken">Cancels the fixture and discovery.</param>
    /// <returns>Whether both the fallback map and explicit inputs match.</returns>
    private static async Task<bool> CheckGeneratedIndexAsync(bool[] managed, CancellationToken cancellationToken)
    {
        using TempDir scratch = new();
        string[] directories = ["first", "second", "third"];
        string[] names = ["Alpha.dll", "Beta.dll"];
        var paths = new FilePath[managed.Length];
        Dictionary<string, string> expected = [with(StringComparer.OrdinalIgnoreCase)];
        var payload = Path.Combine(AppContext.BaseDirectory, ManagedPayload);
        for (var i = 0; i < managed.Length; i++)
        {
            var directory = Directory.CreateDirectory(Path.Combine(scratch.Root, directories[i / names.Length]));
            var name = names[i % names.Length];
            var path = Path.Combine(directory.FullName, name);
            paths[i] = path;
            if (managed[i])
            {
                File.Copy(payload, path);
                _ = expected.TryAdd(name, path);
            }
            else
            {
                await File.WriteAllTextAsync(path, "not managed", cancellationToken);
            }
        }

        FilePath[] inputs = [paths[0], paths[1], paths[0], paths[2]];
        DirectoryPath[] fallbacks = [paths[0].Directory, paths[^1].Directory, paths[2].Directory, paths[^1].Directory];
        LocalAssemblySource source = new(TargetFramework, inputs, fallbacks);
        await using var groups = source.DiscoverAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        if (!await groups.MoveNextAsync() || groups.Current.FallbackIndex.Count != expected.Count)
        {
            return false;
        }

        foreach (var (name, path) in expected)
        {
            if (!groups.Current.FallbackIndex.TryGetValue(name.ToLowerInvariant(), out var resolved) || resolved != path)
            {
                return false;
            }
        }

        return groups.Current.AssemblyPaths.AsSpan().SequenceEqual(
            [inputs[0].Value, inputs[1].Value, inputs[2].Value, inputs[3].Value]);
    }

    /// <summary>Creates a managed assembly file at the requested fixture path.</summary>
    /// <param name="dir">Containing directory.</param>
    /// <param name="name">File name.</param>
    /// <returns>Absolute path of the created file.</returns>
    private static async Task<string> Touch(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        var source = Path.Combine(AppContext.BaseDirectory, ManagedPayload);
        await File.WriteAllBytesAsync(path, await File.ReadAllBytesAsync(source));
        return path;
    }

    /// <summary>Returns the first AssemblyGroup yielded by <paramref name="src"/>.</summary>
    /// <param name="src">Source to enumerate.</param>
    /// <returns>The first yielded group.</returns>
    private static async Task<AssemblyGroup> FirstGroup(LocalAssemblySource src)
    {
        List<AssemblyGroup> groups = [];
        await foreach (var g in src.DiscoverAsync())
        {
            groups.Add(g);
        }

        return groups[0];
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class TempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempDir"/> class.</summary>
        public TempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-las-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path to the scratch root.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
