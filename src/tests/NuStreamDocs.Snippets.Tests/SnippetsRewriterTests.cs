// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Snippets.Tests;

/// <summary>Behavior tests for <c>SnippetsRewriter</c>.</summary>
public class SnippetsRewriterTests
{
    /// <summary>Back edges truncate only their own include, leaving surrounding text and independent includes intact.</summary>
    /// <param name="cancellationToken">Cancels fixture writes.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedIncludeCyclesKeepIndependentSiblings(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumDepth = 5;
        await Gen.Select(Gen.Int[1, MaximumDepth], Gen.Int[0, MaximumDepth]).SampleAsync(
            async (depth, ancestor) =>
            {
                using var fixture = new SnippetFixture();
                for (var i = 0; i < depth; i++)
                {
                    var next = i + 1 == depth ? ancestor % depth : i + 1;
                    var source = $"before-{i}\n--8<-- \"p{next}.md\"\nafter-{i}\n";
                    await File.WriteAllTextAsync(Path.Combine(fixture.Root, $"p{i}.md"), source, cancellationToken);
                }

                await File.WriteAllTextAsync(Path.Combine(fixture.Root, "kept.md"), "kept\n", cancellationToken);
                var actual = fixture.Rewrite("--8<-- \"p0.md\"\n--8<-- \"kept.md\"\n");
                var prefix = new StringBuilder();
                var suffix = new StringBuilder();
                for (var i = 0; i < depth; i++)
                {
                    _ = prefix.Append($"before-{i}\n");
                    _ = suffix.Append($"after-{depth - 1 - i}\n");
                }

                _ = suffix.Append("kept\n");
                await Assert.That(actual).StartsWith(prefix.ToString());
                await Assert.That(actual).Contains("snippet cycle detected");
                await Assert.That(actual).EndsWith(suffix.ToString());
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>A simple include splices the file contents inline.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SimpleIncludeSplicesFile()
    {
        using SnippetFixture fixture = new();
        fixture.Write("intro.md", "Hello from snippet.\n");
        const string Source = "Before.\n--8<-- \"intro.md\"\nAfter.";
        var result = fixture.Rewrite(Source);
        await Assert.That(result).IsEqualTo("Before.\nHello from snippet.\nAfter.");
    }

    /// <summary>Recursive includes expand transitively.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RecursiveIncludeExpands()
    {
        using SnippetFixture fixture = new();
        fixture.Write("a.md", "A then\n--8<-- \"b.md\"\n");
        fixture.Write("b.md", "B body\n");
        var result = fixture.Rewrite("--8<-- \"a.md\"\n");
        await Assert.That(result).IsEqualTo("A then\nB body\n");
    }

    /// <summary>A self-referencing snippet renders an error rather than recursing forever.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CycleProducesErrorBlock()
    {
        using SnippetFixture fixture = new();
        fixture.Write("loop.md", "loop\n--8<-- \"loop.md\"\n");
        var result = fixture.Rewrite("--8<-- \"loop.md\"\n");
        await Assert.That(result).Contains("snippet cycle detected");
    }

    /// <summary>Missing snippet produces an error block instead of silent omission.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingSnippetProducesErrorBlock()
    {
        using SnippetFixture fixture = new();
        var result = fixture.Rewrite("--8<-- \"nope.md\"\n");
        await Assert.That(result).Contains("snippet not found");
    }

    /// <summary>Paths that resolve outside the base directory are refused.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PathEscapeIsRefused()
    {
        using SnippetFixture fixture = new();
        var result = fixture.Rewrite("--8<-- \"../escape.md\"\n");
        await Assert.That(result).Contains("snippet path escapes base directory");
    }

    /// <summary>An indented marker still triggers the include.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IndentedMarkerStillTriggers()
    {
        using SnippetFixture fixture = new();
        fixture.Write("foo.md", "X");
        var result = fixture.Rewrite("    --8<-- \"foo.md\"\n");
        await Assert.That(result).IsEqualTo("X");
    }

    /// <summary>Source with no markers round-trips byte-for-byte.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PlainTextRoundTrips()
    {
        using SnippetFixture fixture = new();
        const string Source = "No includes here at all.";
        await Assert.That(fixture.Rewrite(Source)).IsEqualTo(Source);
    }

    /// <summary>Empty input yields empty output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInputEmptyOutput()
    {
        using SnippetFixture fixture = new();
        await Assert.That(fixture.Rewrite(string.Empty)).IsEqualTo(string.Empty);
    }

    /// <summary>Leaves ordinary text and invalid include directives exactly as written.</summary>
    /// <param name="source">Input that is not a valid line-start directive.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("--8<--\t  ")]
    [Arguments("--8<-- unquoted.md\n")]
    [Arguments("--8<-- \"not-closed.md\r\n")]
    [Arguments("--8<-- \"#only-section\"\n")]
    [Arguments("Héllo \"there\"\r\nordinary --8<-- \"quoted.md\"\nlast")]
    public async Task Rewrite_NonDirectives_PreservesExactText(string source)
    {
        using SnippetFixture fixture = new();
        await Assert.That(fixture.Rewrite(source)).IsEqualTo(source);
    }

    /// <summary>Refuses a long acyclic include chain without substituting its final contents.</summary>
    /// <param name="cancellationToken">Token that cancels fixture writes.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_LongAcyclicChain_ReportsDepthLimit(CancellationToken cancellationToken)
    {
        using SnippetFixture fixture = new();
        const int FileCount = 10;
        const string BeyondLimit = "End of chain";
        for (var i = 0; i < FileCount; i++)
        {
            var source = i == FileCount - 1 ? BeyondLimit : $"--8<-- \"part-{i + 1}.md\"\n";
            await File.WriteAllTextAsync(Path.Combine(fixture.Root, $"part-{i}.md"), source, cancellationToken);
        }

        var expanded = fixture.Rewrite("--8<-- \"part-0.md\"\n");
        await Assert.That(expanded).Contains("snippet include depth exceeded");
        await Assert.That(expanded).DoesNotContain(BeyondLimit);
    }

    /// <summary>Disposable scratch directory + helper that drives the rewriter against it.</summary>
    private sealed class SnippetFixture : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="SnippetFixture"/> class.</summary>
        public SnippetFixture()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-snippets-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path to the temporary base directory.</summary>
        public string Root { get; }

        /// <summary>Writes <paramref name="content"/> to <paramref name="relativePath"/> under the fixture root.</summary>
        /// <param name="relativePath">Path relative to <c>Root</c>.</param>
        /// <param name="content">UTF-16 content.</param>
        public void Write(string relativePath, string content)
        {
            var absolute = Path.Combine(Root, relativePath);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
            File.WriteAllText(absolute, content);
        }

        /// <summary>Drives the rewriter against the fixture root.</summary>
        /// <param name="source">UTF-16 source.</param>
        /// <returns>Rewritten text.</returns>
        public string Rewrite(string source)
        {
            var bytes = Encoding.UTF8.GetBytes(source);
            ArrayBufferWriter<byte> sink = new(Math.Max(bytes.Length, 1));
            ConcurrentDictionary<byte[], byte[]> cache = new(ByteArrayComparer.Instance);
            SnippetsRewriter.Rewrite(bytes, Root, cache, sink);
            return Encoding.UTF8.GetString(sink.WrittenSpan);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // Already deleted — nothing to clean up.
            }
        }
    }
}
