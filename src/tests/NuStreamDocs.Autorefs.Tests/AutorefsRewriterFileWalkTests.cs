// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>End-to-end file-walk tests for <c>AutorefsRewriter</c>.</summary>
public class AutorefsRewriterFileWalkTests
{
    /// <summary>The PageFile fixture value.</summary>
    private const string PageFile = "page.html";

    /// <summary>RewriteAll resolves markers across files in a temp directory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteAllResolves()
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, PageFile), "see <a href=\"@autoref:Foo\">Foo</a>");

        AutorefsRegistry registry = new();
        registry.Register("Foo"u8, [.. "/api/foo.html"u8], default);

        var count = AutorefsRewriter.RewriteAll(temp.Root, registry);
        await Assert.That(count).IsEqualTo(1);
        var html = await File.ReadAllTextAsync(Path.Combine(temp.Root, PageFile));
        await Assert.That(html).Contains("/api/foo.html");
    }

    /// <summary>Both file walks skip files without reference markers and retain their original bytes.</summary>
    /// <param name="logged">Whether to use the diagnostic overload.</param>
    /// <param name="cancellationToken">Cancellation for test file operations.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RewriteAll_SkipsPlainSibling(bool logged, CancellationToken cancellationToken)
    {
        const string Plain = "<p>Plain sibling</p>";
        using ScratchDir temp = new();
        var plain = Path.Combine(temp.Root, "untouched.html");
        var linked = Path.Combine(temp.Root, PageFile);
        await File.WriteAllTextAsync(plain, Plain, cancellationToken);
        await File.WriteAllTextAsync(linked, "<a href=\"@autoref:foo\">link</a>", cancellationToken);
        var registry = new AutorefsRegistry();
        registry.Register("foo"u8, [.. "/file.html"u8], default);

        if (logged)
        {
            var totals = AutorefsRewriter.RewriteAll(temp.Root, registry, NullLogger.Instance);
            await Assert.That(totals).IsEqualTo((1, 0));
        }
        else
        {
            await Assert.That(AutorefsRewriter.RewriteAll(temp.Root, registry)).IsEqualTo(1);
        }

        await Assert.That(await File.ReadAllTextAsync(plain, cancellationToken)).IsEqualTo(Plain);
        await Assert.That(await File.ReadAllTextAsync(linked, cancellationToken)).IsEqualTo("<a href=\"/file.html\">link</a>");
    }

    /// <summary>RewriteAll with logger reports resolved + missing counts.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteAllLoggedReportsCounts()
    {
        using ScratchDir temp = new();
        var pagePath = Path.Combine(temp.Root, PageFile);
        await File.WriteAllTextAsync(
            pagePath,
            "<a href=\"@autoref:Resolved\">x</a> and <a href=\"@autoref:Missing\">y</a>");

        AutorefsRegistry registry = new();
        registry.Register("Resolved"u8, [.. "/r.html"u8], default);

        var (resolved, missing) = AutorefsRewriter.RewriteAll(temp.Root, registry, NullLogger.Instance);
        await Assert.That(resolved).IsEqualTo(1);
        await Assert.That(missing).IsEqualTo(1);
    }

    /// <summary>RewriteAll on a non-existent directory returns zero.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteAllMissingDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"smkd-ar-missing-{Guid.NewGuid():N}");
        await Assert.That(AutorefsRewriter.RewriteAll(path, new())).IsEqualTo(0);
    }

    /// <summary>RewriteAll(logger) on a non-existent directory returns zeros.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteAllLoggedMissingDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"smkd-ar-missing-{Guid.NewGuid():N}");
        var (r, m) = AutorefsRewriter.RewriteAll(path, new(), NullLogger.Instance);
        await Assert.That(r).IsEqualTo(0);
        await Assert.That(m).IsEqualTo(0);
    }

    /// <summary>RewriteOne returns false when the source contains no markers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteOneNoMarkers()
    {
        using ScratchDir temp = new();
        var path = Path.Combine(temp.Root, "plain.html");
        await File.WriteAllTextAsync(path, "<p>plain</p>");
        await Assert.That(AutorefsRewriter.RewriteOne(path, new())).IsFalse();
    }

    /// <summary>RewriteOne returns true even when no marker resolves — the rewriter still collapses each marker to <c>#</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteOneAllMissingCollapsesToNoOpAnchor()
    {
        using ScratchDir temp = new();
        var path = Path.Combine(temp.Root, "missing.html");
        await File.WriteAllTextAsync(path, "<a href=\"@autoref:NotInRegistry\">x</a>");
        await Assert.That(AutorefsRewriter.RewriteOne(path, new())).IsTrue();
        var rewritten = await File.ReadAllTextAsync(path);
        await Assert.That(rewritten).IsEqualTo("<a href=\"#\">x</a>");
    }

    /// <summary>RewriteOne returns true when at least one marker resolves.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteOneResolves()
    {
        using ScratchDir temp = new();
        var path = Path.Combine(temp.Root, "good.html");
        await File.WriteAllTextAsync(path, "<a href=\"@autoref:Foo\">x</a>");
        AutorefsRegistry registry = new();
        registry.Register("Foo"u8, [.. "/foo.html"u8], default);
        await Assert.That(AutorefsRewriter.RewriteOne(path, registry)).IsTrue();
        var rewritten = await File.ReadAllTextAsync(path);
        await Assert.That(rewritten).Contains("/foo.html");
    }

    /// <summary>RewriteOne rejects empty path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteOneRejectsEmptyPath()
    {
        var ex = Assert.Throws<ArgumentException>(static () =>
            AutorefsRewriter.RewriteOne(string.Empty, new()));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>RewriteAll rejects empty path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewriteAllRejectsEmptyPath()
    {
        var ex = Assert.Throws<ArgumentException>(static () =>
            AutorefsRewriter.RewriteAll(string.Empty, new()));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-ar-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch directory.</summary>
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
