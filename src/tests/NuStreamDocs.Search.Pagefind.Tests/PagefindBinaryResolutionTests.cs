// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Pagefind.Tests;

/// <summary>Verifies executable lookup without changing the process environment.</summary>
public sealed class PagefindBinaryResolutionTests
{
    /// <summary>Linux test executable name.</summary>
    private const string BinaryName = "pagefind";

    /// <summary>Specific Linux runtime identifier distinct from the bundled folder.</summary>
    private const string MuslRuntime = "linux-musl-x64";

    /// <summary>The configured override takes priority over any other executable.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveBundledBinary_ExistingOverride_PrefersOverride()
    {
        using var files = new PagefindTestFiles();
        _ = CreateBundledBinary(files.Root, MuslRuntime, BinaryName);

        var path = PagefindCli.ResolveBundledBinary(files.Binary, files.Root, MuslRuntime, Architecture.X64, false, false);

        await Assert.That(path).IsEqualTo(files.Binary);
    }

    /// <summary>The exact runtime takes priority even when an explicit override was deleted.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveBundledBinary_DeletedOverride_PrefersExactRuntime()
    {
        using var files = new PagefindTestFiles();
        File.Delete(files.Binary);
        var expected = CreateBundledBinary(files.Root, MuslRuntime, BinaryName);
        _ = CreateBundledBinary(files.Root, "linux-x64", BinaryName);

        var path = PagefindCli.ResolveBundledBinary(files.Binary, files.Root, MuslRuntime, Architecture.X64, false, false);

        await Assert.That(path).IsEqualTo(expected);
    }

    /// <summary>A specific runtime can use a binary from a compatible bundled folder.</summary>
    /// <param name="runtime">Specific runtime reported by the host.</param>
    /// <param name="architecture">Host CPU architecture.</param>
    /// <param name="windows">Whether the host runs Windows.</param>
    /// <param name="macOs">Whether the host runs macOS.</param>
    /// <param name="bundledRuntime">Expected compatible folder name.</param>
    /// <param name="fileName">Expected executable file name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(MuslRuntime, Architecture.X64, false, false, "linux-x64", BinaryName)]
    [Arguments("osx.15-arm64", Architecture.Arm64, false, true, "osx-arm64", BinaryName)]
    [Arguments("win10-x86", Architecture.X86, true, false, "win-x64", "pagefind.exe")]
    public async Task ResolveBundledBinary_ExactRuntimeMissing_UsesCompatibleBundle(
        string runtime,
        Architecture architecture,
        bool windows,
        bool macOs,
        string bundledRuntime,
        string fileName)
    {
        using var files = new PagefindTestFiles();
        var expected = CreateBundledBinary(files.Root, bundledRuntime, fileName);

        var path = PagefindCli.ResolveBundledBinary(default, files.Root, runtime, architecture, windows, macOs);

        await Assert.That(path).IsEqualTo(expected);
    }

    /// <summary>The first executable in the search path wins after all bundle candidates miss.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveSearchPath_MultipleDirectories_UsesFirstMatch()
    {
        using var files = new PagefindTestFiles();
        var missing = Path.Combine(files.Root, "missing");
        var later = Path.Combine(files.Root, "later");
        _ = Directory.CreateDirectory(later);
        File.WriteAllBytes(Path.Combine(later, BinaryName), []);
        var searchPath = string.Join(Path.PathSeparator, missing, files.Root, later);

        var path = PagefindCli.ResolveSearchPath(searchPath, false);

        await Assert.That(path).IsEqualTo(files.Binary);
    }

    /// <summary>An absent or empty search path yields no executable.</summary>
    /// <param name="searchPath">Executable search path provided by the host.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments((string?)null)]
    [Arguments("")]
    public async Task ResolveSearchPath_NoDirectories_ReturnsNull(string? searchPath)
    {
        var path = PagefindCli.ResolveSearchPath(searchPath, false);

        await Assert.That(path).IsNull();
    }

    /// <summary>Returns no bundled path when neither runtime directory contains the file.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveBundledBinary_EmptyRuntimeFolders_ReturnsNull()
    {
        using var files = new PagefindTestFiles();
        var path = PagefindCli.ResolveBundledBinary(default, files.Root, MuslRuntime, Architecture.X64, false, false);

        await Assert.That(path).IsNull();
    }

    /// <summary>Host lookup returns only an executable path that exists.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveHostBinary_NoOverride_OnlyReturnsExistingFile()
    {
        var path = PagefindCli.ResolveHostBinary(default);

        await Assert.That(path is null || File.Exists(path.Value.Value)).IsTrue();
    }

    /// <summary>Creates a bundled executable placeholder under an isolated test root.</summary>
    /// <param name="root">Application directory.</param>
    /// <param name="rid">Runtime folder name.</param>
    /// <param name="fileName">Executable file name.</param>
    /// <returns>Path of the placeholder.</returns>
    private static FilePath CreateBundledBinary(string root, string rid, string fileName)
    {
        var directory = Path.Combine(root, "runtimes", rid, "native");
        _ = Directory.CreateDirectory(directory);
        var binary = Path.Combine(directory, fileName);
        File.WriteAllBytes(binary, []);
        return binary;
    }
}
