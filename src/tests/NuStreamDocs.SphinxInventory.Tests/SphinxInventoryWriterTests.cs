// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Autorefs;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.SphinxInventory.Tests;

/// <summary>End-to-end coverage for the Sphinx <c>objects.inv</c> writer.</summary>
public class SphinxInventoryWriterTests
{
    /// <summary>Filename of the Sphinx inventory fixture.</summary>
    private const string InventoryFileName = "objects.inv";

    /// <summary>The header is plain UTF-8 with the four canonical lines.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeaderIsCanonicalSphinxV2()
    {
        using InventoryFixture fixture = new();
        SphinxInventoryWriter.Write(fixture.Path, new("MyDocs", "1.2.3", InventoryFileName), new());
        var bytes = await File.ReadAllBytesAsync(fixture.Path);
        var header = ReadHeaderText(bytes, out _);
        await Assert.That(header).IsEqualTo(
            "# Sphinx inventory version 2\n# Project: MyDocs\n# Version: 1.2.3\n# The remainder of this file is compressed using zlib.\n");
    }

    /// <summary>The inventory keeps both header fields when the caller omits their values.</summary>
    /// <param name="cancellationToken">Cancels reading the inventory.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingHeaderValuesStillProduceFourLines(CancellationToken cancellationToken)
    {
        using InventoryFixture fixture = new();
        var options = SphinxInventoryOptions.Default with { ProjectName = null!, Version = null! };
        SphinxInventoryWriter.Write(fixture.Path, options, new());
        var bytes = await File.ReadAllBytesAsync(fixture.Path, cancellationToken);
        await Assert.That(ReadHeaderText(bytes, out _)).IsEqualTo(
            "# Sphinx inventory version 2\n# Project: \n# Version: \n# The remainder of this file is compressed using zlib.\n");
    }

    /// <summary>Body is zlib-compressed and decompresses to per-entry lines in the documented format.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BodyDecompressesToEntryLines()
    {
        using InventoryFixture fixture = new();
        AutorefsRegistry registry = new();
        var page = "api/MyType.html"u8.ToArray();
        registry.Register("MyType"u8, page, default);
        registry.Register("MyType.Method"u8, page, "method"u8);
        SphinxInventoryWriter.Write(fixture.Path, SphinxInventoryOptions.Default, registry);

        var bytes = await File.ReadAllBytesAsync(fixture.Path);
        _ = ReadHeaderText(bytes, out var bodyOffset);
        var body = DecompressBody(bytes, bodyOffset);
        var rows = body.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Array.Sort(rows, StringComparer.Ordinal);
        await Assert.That(string.Join('\n', rows)).IsEqualTo(
            "MyType std:label -1 api/MyType.html -\nMyType.Method std:label -1 api/MyType.html#method -");
    }

    /// <summary>Compares the complete decompressed inventory with a simple text model over UTF-8 entries.</summary>
    /// <param name="cancellationToken">Cancels generated writes.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InventoryRoundTripsGeneratedUnicodeEntries(CancellationToken cancellationToken)
    {
        using InventoryFixture fixture = new();
        var parts = Gen.OneOf("type", "Café", "文档", "🦕", "α", "𠀀", "api-name").Array[1, 8];
        var names = parts.Select(static values => string.Join('.', values));
        Gen.Select(Gen.OneOf(string.Empty, "项目 🦕", "My Docs"), names.Array[0, 160])
            .Sample(
                test => MatchesInventoryModel(fixture.Path, test.Item1, test.Item2, cancellationToken),
                seed: "0000007mYRGG",
                iter: 96,
                threads: 1);
    }

    /// <summary>The registered builder exports the selected registry and options under its output root.</summary>
    /// <param name="cancellationToken">Cancels builds and inventory reads.</param>
    /// <returns>The verification task.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedBuilderInventoriesUseTheRegisteredRegistryAndOptions(CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const string Configured = "configured";
        const int MaxNameLength = 16;
        var name = Gen.String[Gen.Char['a', 'z'], 1, MaxNameLength];
        return Gen.Select(name, name, Gen.OneOf("default", "registry", Configured)).SampleAsync(
            async (label, version, mode) =>
            {
                using InventoryFixture fixture = new();
                var docs = Directory.CreateDirectory(Path.Combine(fixture.Directory, "docs"));
                var output = Path.Combine(fixture.Directory, "site");
                await File.WriteAllTextAsync(Path.Combine(docs.FullName, "index.md"), "# Guide", cancellationToken);
                var filename = mode == Configured ? $"{label}.objects.inv" : InventoryFileName;
                var project = mode == Configured ? label : "NuStreamDocs";
                var exportedVersion = mode == Configured ? version : string.Empty;
                var builder = new DocBuilder().WithInput(docs.FullName).WithOutput(output);
                AutorefsRegistry registry = new();
                _ = mode switch
                {
                    "default" => builder.UseSphinxInventory(),
                    "registry" => builder.UseSphinxInventory(registry),
                    _ => builder.UseSphinxInventory(registry, new(label, version, filename)),
                };
                registry.Register(Encoding.UTF8.GetBytes(label), Encoding.UTF8.GetBytes($"{label}.html"), Encoding.UTF8.GetBytes(version));
                await builder.BuildAsync(cancellationToken);
                var bytes = await File.ReadAllBytesAsync(Path.Combine(output, filename), cancellationToken);
                var header = ReadHeaderText(bytes, out var offset);
                var expected = mode == "default" ? string.Empty : $"{label} std:label -1 {label}.html#{version} -\n";
                return header == $"# Sphinx inventory version 2\n# Project: {project}\n# Version: {exportedVersion}\n# The remainder of this file is compressed using zlib.\n"
                    && DecompressBody(bytes, offset) == expected
                    && (filename == InventoryFileName || !File.Exists(Path.Combine(output, InventoryFileName)));
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Verifies a Sphinx label larger than a regular inventory buffer is not truncated.</summary>
    /// <param name="cancellationToken">Cancels the fixture write.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InventoryPreservesAnEntryLargerThanTheCompressionBuffer(CancellationToken cancellationToken)
    {
        using InventoryFixture fixture = new();
        const int LongLabelCharacters = 20_000;
        var name = new string('文', LongLabelCharacters);
        await Assert.That(MatchesInventoryModel(fixture.Path, "Large inventory", ["first", name, "middle", name, "last"], cancellationToken))
            .IsTrue();
    }

    /// <summary>An empty registry still produces a valid (header-only + empty zlib) inventory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyRegistryProducesValidFile()
    {
        using InventoryFixture fixture = new();
        SphinxInventoryWriter.Write(fixture.Path, SphinxInventoryOptions.Default, new());
        var bytes = await File.ReadAllBytesAsync(fixture.Path);
        _ = ReadHeaderText(bytes, out var bodyOffset);
        var body = DecompressBody(bytes, bodyOffset);
        await Assert.That(body).IsEqualTo(string.Empty);
    }

    /// <summary>Plugin emits the file at finalize time using the shared registry.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PluginEmitsFileAtFinalize()
    {
        using InventoryFixture fixture = new();
        AutorefsRegistry registry = new();
        registry.Register("Foo"u8, [.. "api/Foo.html"u8], default);
        SphinxInventoryPlugin plugin = new(registry, new("X", string.Empty, InventoryFileName));
        BuildFinalizeContext context = new(fixture.Directory, []);
        await plugin.FinalizeAsync(context, CancellationToken.None);

        var path = Path.Combine(fixture.Directory, InventoryFileName);
        await Assert.That(plugin.Name.SequenceEqual("sphinx-inventory"u8)).IsTrue();
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(File.Exists(path)).IsTrue();
        var bytes = await File.ReadAllBytesAsync(path);
        _ = ReadHeaderText(bytes, out var bodyOffset);
        var body = DecompressBody(bytes, bodyOffset);
        await Assert.That(body).IsEqualTo("Foo std:label -1 api/Foo.html -\n");
    }

    /// <summary>UseSphinxInventory(builder) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSphinxInventoryRegistersWithDefault()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseSphinxInventory()).IsSameReferenceAs(builder);
    }

    /// <summary>UseSphinxInventory(builder, registry) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSphinxInventoryRegistersWithRegistry()
    {
        DocBuilder builder = new();
        AutorefsRegistry registry = new();
        await Assert.That(builder.UseSphinxInventory(registry)).IsSameReferenceAs(builder);
    }

    /// <summary>UseSphinxInventory(builder, registry, options) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSphinxInventoryRegistersWithOptions()
    {
        DocBuilder builder = new();
        AutorefsRegistry registry = new();
        await Assert.That(builder.UseSphinxInventory(registry, SphinxInventoryOptions.Default)).IsSameReferenceAs(builder);
    }

    /// <summary>Verifies the Sphinx header and label rows using an independent text writer.</summary>
    /// <param name="path">Inventory path.</param>
    /// <param name="project">Project displayed in the header.</param>
    /// <param name="names">Label name fragments.</param>
    /// <param name="cancellationToken">Cancels fixture generation.</param>
    /// <returns>True when header and all decompressed rows match.</returns>
    private static bool MatchesInventoryModel(
        string path,
        string project,
        string[] names,
        CancellationToken cancellationToken)
    {
        const string Version = "2.1-β";
        const int LinkKinds = 3;
        var expectedHeader = $"# Sphinx inventory version 2\n# Project: {project}\n# Version: {Version}\n# The remainder of this file is compressed using zlib.\n";
        var expectedRows = new string[names.Length];
        AutorefsRegistry registry = new();
        for (var i = 0; i < names.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = $"{i}.{names[i]}";
            var page = $"api/{i}/";
            var fragment = (i % LinkKinds) switch
            {
                0 => string.Empty,
                1 => name,
                _ => "概要",
            };
            registry.Register(Encoding.UTF8.GetBytes(name), Encoding.UTF8.GetBytes(page), Encoding.UTF8.GetBytes(fragment));
            var url = fragment.Length is 0 ? page : $"{page}#{fragment}";
            expectedRows[i] = $"{name} std:label -1 {url} -";
        }

        SphinxInventoryWriter.Write(path, new(project, Version, InventoryFileName), registry);
        var bytes = File.ReadAllBytes(path);
        var header = ReadHeaderText(bytes, out var bodyOffset);
        var body = DecompressBody(bytes, bodyOffset);
        var actualRows = body.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Array.Sort(expectedRows, StringComparer.Ordinal);
        Array.Sort(actualRows, StringComparer.Ordinal);
        return header == expectedHeader && (expectedRows.Length is 0 || body.EndsWith('\n')) && actualRows.AsSpan().SequenceEqual(expectedRows);
    }

    /// <summary>Reads the four header lines as UTF-8 text and returns the offset of the first compressed byte.</summary>
    /// <param name="bytes">File bytes.</param>
    /// <param name="bodyOffset">Output: the offset of the first byte after the four header lines.</param>
    /// <returns>The decoded header text.</returns>
    private static string ReadHeaderText(byte[] bytes, out int bodyOffset)
    {
        const int headerLineCount = 4;
        var newlines = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] is (byte)'\n')
            {
                newlines++;
            }

            if (newlines is not headerLineCount)
            {
                continue;
            }

            bodyOffset = i + 1;
            return Encoding.UTF8.GetString(bytes, 0, bodyOffset);
        }

        bodyOffset = bytes.Length;
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Decompresses the zlib-compressed body and returns it as UTF-8 text.</summary>
    /// <param name="bytes">Full file bytes.</param>
    /// <param name="bodyOffset">Offset of the first compressed byte.</param>
    /// <returns>Decoded body text.</returns>
    private static string DecompressBody(byte[] bytes, int bodyOffset)
    {
        using MemoryStream input = new(bytes, bodyOffset, bytes.Length - bodyOffset);
        using ZLibStream zlib = new(input, CompressionMode.Decompress);
        using MemoryStream output = new();
        zlib.CopyTo(output);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    /// <summary>Throwaway file under the test temp dir.</summary>
    private sealed class InventoryFixture : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="InventoryFixture"/> class.</summary>
        public InventoryFixture()
        {
            Directory = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"smkd-inv-{Guid.NewGuid():N}");
            _ = System.IO.Directory.CreateDirectory(Directory);
            Path = System.IO.Path.Combine(Directory, InventoryFileName);
        }

        /// <summary>Gets the temp directory hosting the inventory file.</summary>
        public string Directory { get; }

        /// <summary>Gets the absolute path of the inventory file.</summary>
        public string Path { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                return;
            }

            System.IO.Directory.Delete(Directory, true);
        }
    }
}
