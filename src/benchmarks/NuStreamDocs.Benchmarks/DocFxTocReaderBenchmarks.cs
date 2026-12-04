// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Config.DocFx;
using NuStreamDocs.Nav;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures reading and resolving a DocFX table of contents and its referenced files.</summary>
[DebuggerDisplay("DocFxTocReaderBenchmarks: SectionCount={SectionCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class DocFxTocReaderBenchmarks
{
    /// <summary>Reserves space for one root section reference.</summary>
    private const int BytesPerSection = 120;

    /// <summary>Temporary docs root holding the fixture files.</summary>
    private DirectoryPath _root;

    /// <summary>Gets or sets the number of referenced section tables of contents.</summary>
    [Params(1, 32)]
    public int SectionCount { get; set; }

    /// <summary>Gets the fixed entries in the root table of contents.</summary>
    private static ReadOnlySpan<byte> RootEntries => """
        - name: Home
          href: index.md
        - name: Release Notes
          href: https://docs.example.test/releases/

        """u8;

    /// <summary>Gets the leaf entries and inline group in each referenced table of contents.</summary>
    private static ReadOnlySpan<byte> SectionEntries => """
        - name: Introduction
          href: intro.md
        - name: Reference
          items:
          - name: Settings
            href: settings.md
          - name: Troubleshooting
            href: troubleshooting.md

        """u8;

    /// <summary>Writes a root table of contents and the referenced section files.</summary>
    /// <returns>A task that completes when the fixture files have been written.</returns>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Path.Combine(
            Path.GetTempPath(),
            StringCompose.Concat("nstd-docfx-bench-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)));
        _ = _root.Create();

        ArrayBufferWriter<byte> toc = new(RootEntries.Length + (SectionCount * BytesPerSection));
        toc.Write(RootEntries);
        byte[] sectionBytes = [.. SectionEntries];
        for (var section = 0; section < SectionCount; section++)
        {
            var sectionRoot = (_root / StringCompose.ConcatInt("guide-", section)).Create();
            var sectionToc = sectionRoot.File(DocFxTocReader.TocFileName);
            await sectionToc.WriteAllBytesAsync(sectionBytes, CancellationToken.None).ConfigureAwait(false);

            toc.Write("- name: Guide "u8);
            Utf8StringWriter.WriteInt32(toc, section);
            toc.Write("\n  href: guide-"u8);
            Utf8StringWriter.WriteInt32(toc, section);
            toc.Write("/\n  homepage: guide-"u8);
            Utf8StringWriter.WriteInt32(toc, section);
            toc.Write("/index.md\n"u8);
        }

        var rootToc = _root.File(DocFxTocReader.TocFileName);
        await rootToc.WriteAllBytesAsync(toc.WrittenMemory, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Deletes the temporary fixture files.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [GlobalCleanup]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Loads navigation, resolving includes against their source directories.</summary>
    /// <returns>Root-relative navigation entries and their descendants.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public NavEntry[] ReadTree() => DocFxTocReader.ReadTree(_root);
}
