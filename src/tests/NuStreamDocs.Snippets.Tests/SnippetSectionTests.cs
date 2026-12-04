// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Snippets.Tests;

/// <summary>Section-marker include support — <c>--8&lt;-- "file#name"</c> + <c>&lt;!-- @section name --&gt;</c>.</summary>
public class SnippetSectionTests
{
    /// <summary>Document path.</summary>
    private const string DocumentPath = "doc.md";

    /// <summary>Section-include splices only the marked block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionIncludeSplicesOnlySection()
    {
        using SnippetFixture fixture = new();
        fixture.Write(DocumentPath, "Header\n<!-- @section example -->\nA\nB\n<!-- @endsection -->\nFooter\n");
        var result = fixture.Rewrite("Before.\n--8<-- \"doc.md#example\"\nAfter.");
        await Assert.That(result).IsEqualTo("Before.\nA\nB\nAfter.");
    }

    /// <summary>An unknown section name produces an error block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownSectionProducesErrorBlock()
    {
        using SnippetFixture fixture = new();
        fixture.Write(DocumentPath, "no markers here\n");
        var result = fixture.Rewrite("--8<-- \"doc.md#missing\"\n");
        await Assert.That(result).Contains("snippet section not found");
    }

    /// <summary>Section markers that surround the entire file behave like a whole-file include.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FullFileSectionMatches()
    {
        using SnippetFixture fixture = new();
        fixture.Write(DocumentPath, "<!-- @section all -->\nbody\n<!-- @endsection -->\n");
        var result = fixture.Rewrite("--8<-- \"doc.md#all\"\n");
        await Assert.That(result).IsEqualTo("body\n");
    }

    /// <summary>Section names are matched verbatim — case differences miss.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionNameIsCaseSensitive()
    {
        using SnippetFixture fixture = new();
        fixture.Write(DocumentPath, "<!-- @section Example -->\nbody\n<!-- @endsection -->\n");
        var result = fixture.Rewrite("--8<-- \"doc.md#example\"\n");
        await Assert.That(result).Contains("snippet section not found");
    }

    /// <summary>Two sections in the same file resolve independently.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TwoSectionsResolveIndependently()
    {
        using SnippetFixture fixture = new();
        fixture.Write(
            DocumentPath,
            "<!-- @section first -->\nA\n<!-- @endsection -->\n<!-- @section second -->\nB\n<!-- @endsection -->\n");
        var result = fixture.Rewrite("--8<-- \"doc.md#second\"\n");
        await Assert.That(result).IsEqualTo("B\n");
    }

    /// <summary>Section content can itself contain other includes; they expand inside the slice.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionBodyExpandsNestedIncludes()
    {
        using SnippetFixture fixture = new();
        fixture.Write("inner.md", "INNER\n");
        fixture.Write(
            "outer.md",
            "before\n<!-- @section x -->\n--8<-- \"inner.md\"\n<!-- @endsection -->\nafter\n");
        var result = fixture.Rewrite("--8<-- \"outer.md#x\"\n");
        await Assert.That(result).IsEqualTo("INNER\n");
    }

    /// <summary>Preserves the exact body when CRLF markers or indentation are used.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryFind_CrlfAndIndentedEnd_ReturnsOnlyTheBody()
    {
        var source = "\n<!-- @section wrong -->\r\n<!-- @section example -->\r\nLine\r\n  <!-- @endsection -->\r\nFooter"u8;
        var found = SnippetSectionExtractor.TryFind(source, "example"u8, out var start, out var length);
        var extracted = Encoding.UTF8.GetString(source.Slice(start, length));

        await Assert.That(found).IsTrue();
        await Assert.That(extracted).IsEqualTo("Line\r\n");
    }

    /// <summary>Rejects malformed markers and sections with no matching end.</summary>
    /// <param name="source">Incomplete section contents.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<!-- @section example\nSome text\n<!-- @endsection -->")]
    [Arguments("<!-- @section example -->")]
    [Arguments("<!-- @section example -->\nUnclosed section")]
    public async Task TryFind_UnclosedOrMalformedSection_DoesNotReturnBody(string source)
    {
        var found = SnippetSectionExtractor.TryFind(Encoding.UTF8.GetBytes(source), "example"u8, out _, out _);
        await Assert.That(found).IsFalse();
    }

    /// <summary>Test fixture mirroring the one in <c>SnippetsRewriterTests</c>.</summary>
    private sealed class SnippetFixture : IDisposable
    {
        /// <summary>Initial space for expanded snippet content.</summary>
        private const int InitialOutputCapacity = 256;

        /// <summary>Throwaway directory for snippet files.</summary>
        private readonly string _root =
            Path.Combine(Path.GetTempPath(), $"smkd-snippet-section-{Guid.NewGuid():N}");

        /// <summary>Initializes a new instance of the <see cref="SnippetFixture"/> class.</summary>
        public SnippetFixture() => Directory.CreateDirectory(_root);

        /// <summary>Writes <paramref name="content"/> to <paramref name="relativePath"/> in the fixture root.</summary>
        /// <param name="relativePath">Relative path inside the snippet root.</param>
        /// <param name="content">UTF-8 file content.</param>
        public void Write(string relativePath, string content)
        {
            var path = Path.Combine(_root, relativePath);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        /// <summary>Runs the rewriter over <paramref name="source"/> against the fixture root.</summary>
        /// <param name="source">Source markdown.</param>
        /// <returns>Decoded UTF-8 result.</returns>
        public string Rewrite(string source)
        {
            ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
            ConcurrentDictionary<byte[], byte[]> cache = new(ByteArrayComparer.Instance);
            SnippetsRewriter.Rewrite(Encoding.UTF8.GetBytes(source), _root, cache, sink);
            return Encoding.UTF8.GetString(sink.WrittenSpan);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (!Directory.Exists(_root))
            {
                return;
            }

            Directory.Delete(_root, true);
        }
    }
}
