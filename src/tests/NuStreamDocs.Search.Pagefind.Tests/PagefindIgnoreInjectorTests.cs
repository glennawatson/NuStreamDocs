// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;

namespace NuStreamDocs.Search.Pagefind.Tests;

/// <summary>Behavior tests for <see cref="PagefindIgnoreInjector"/>.</summary>
public class PagefindIgnoreInjectorTests
{
    /// <summary>Body opening tag marked for exclusion from indexing.</summary>
    private const string IgnoredBodyTag = "<body data-pagefind-ignore>";

    /// <summary>Default page filename used in directory fixtures.</summary>
    private const string IndexFileName = "index.html";

    /// <summary>Attribute excluding a page from indexing.</summary>
    private const string IgnoreAttribute = "data-pagefind-ignore";

    /// <summary>Page filename for the single-file API fixture.</summary>
    private const string ApiFileName = "x.html";

    /// <summary><c>TryInject</c> adds the attribute immediately after <c>&lt;body</c>, preserving existing attributes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryInjectAddsAttributeAfterBody()
    {
        byte[] input = [.. "<!doctype html><html><head></head><body class=\"x\"><h1>Hi</h1></body></html>"u8];
        var changed = PagefindIgnoreInjector.TryInject(input, out var output);
        await Assert.That(changed).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("<body data-pagefind-ignore class=\"x\">");
    }

    /// <summary><c>TryInject</c> handles a bare <c>&lt;body&gt;</c> with no attributes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryInjectHandlesBareBody()
    {
        byte[] input = [.. "<html><body><p>x</p></body></html>"u8];
        var changed = PagefindIgnoreInjector.TryInject(input, out var output);
        await Assert.That(changed).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output)).Contains(IgnoredBodyTag);
    }

    /// <summary><c>TryInject</c> is idempotent — a page already carrying the attribute is left untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryInjectIsIdempotent()
    {
        byte[] input = [.. "<html><body data-pagefind-ignore class=\"x\"><p>x</p></body></html>"u8];
        var changed = PagefindIgnoreInjector.TryInject(input, out var output);
        await Assert.That(changed).IsFalse();
        await Assert.That(output).IsSameReferenceAs(input);
    }

    /// <summary>An attribute name in a string is not a marker, and uppercase body tags are recognized.</summary>
    /// <param name="source">HTML body with a non-marker attribute.</param>
    /// <param name="expected">Expected opening tag with the marker added.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<body title=\"data-pagefind-ignore\">", "<body data-pagefind-ignore title=\"data-pagefind-ignore\">")]
    [Arguments("<BODY class='page'>", "<BODY data-pagefind-ignore class='page'>")]
    [Arguments("<body title='left > right' data-pagefind-ignore>", "<body title='left > right' data-pagefind-ignore>")]
    [Arguments("<body title=data-pagefind-ignore class=page>", "<body data-pagefind-ignore title=data-pagefind-ignore class=page>")]
    [Arguments("<body hidden>", "<body data-pagefind-ignore hidden>")]
    [Arguments("<body hidden class=page>", "<body data-pagefind-ignore hidden class=page>")]
    [Arguments("<body title=a' class='>", "<body data-pagefind-ignore title=a' class='>")]
    [Arguments("<body DATA-PAGEFIND-IGNORE>", "<body DATA-PAGEFIND-IGNORE>")]
    [Arguments("<!-- <body> --> <body>", "<!-- <body> --> <body data-pagefind-ignore>")]
    [Arguments("<script>const example = '<body>';</script><body>", "<script>const example = '<body>';</script><body data-pagefind-ignore>")]
    [Arguments("<title>literal <body></title><body>", "<title>literal <body></title><body data-pagefind-ignore>")]
    public async Task BodyTagRespectsAttributeNamesAndQuotes(string source, string expected)
    {
        var input = Encoding.UTF8.GetBytes(source);

        var changed = PagefindIgnoreInjector.TryInject(input, out var output);

        await Assert.That(changed).IsEqualTo(source != expected);
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(expected);
    }

    /// <summary>Generated attribute values leave exactly one marker at the configured body tag.</summary>
    /// <param name="cancellationToken">Cancellation for generating HTML fixtures.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InjectedBodyMatchesTheAttributeModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 10_000], Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (page, doubleQuote, hasMarker, includeAngleBracket) = sample;
                var quote = doubleQuote ? '"' : '\'';
                var tail = $" title={quote}Page {page} {(includeAngleBracket ? '>' : '-')} {IgnoreAttribute}{quote}>";
                var expected = Encoding.UTF8.GetBytes($"<body {IgnoreAttribute}{tail}");
                var input = hasMarker ? expected : Encoding.UTF8.GetBytes($"<body{tail}");

                return PagefindIgnoreInjector.TryInject(input, out var output) != hasMarker
                    && output.AsSpan().SequenceEqual(expected)
                    && !PagefindIgnoreInjector.TryInject(output, out var repeat)
                    && ReferenceEquals(repeat, output);
            },
            iter: 256);

    /// <summary><c>TryInject</c> is a no-op on input without a body tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryInjectNoBodyIsNoOp()
    {
        byte[] input = [.. "<html><head><title>t</title></head></html>"u8];
        var changed = PagefindIgnoreInjector.TryInject(input, out var output);
        await Assert.That(changed).IsFalse();
        await Assert.That(output).IsSameReferenceAs(input);
    }

    /// <summary>Incomplete opening tags are preserved byte for byte.</summary>
    /// <param name="html">Unfinished body tag.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<html><body")]
    [Arguments("<html><body class=\"page\"")]
    [Arguments("<html><bodyguard>")]
    [Arguments("<html>no body tag follows")]
    public async Task TryInject_IncompleteOpeningTag_PreservesInput(string html)
    {
        var input = Encoding.UTF8.GetBytes(html);

        await Assert.That(PagefindIgnoreInjector.TryInject(input, out var output)).IsFalse();
        await Assert.That(output).IsSameReferenceAs(input);
    }

    /// <summary>Only a recognized tag delimiter ends the body name.</summary>
    /// <param name="delimiter">Separator between the tag name and its tail.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("\t")]
    [Arguments("\n")]
    [Arguments("\r")]
    [Arguments("/")]
    public async Task TryInject_BodyWithDelimiter_PreservesDelimiter(string delimiter)
    {
        var input = Encoding.UTF8.GetBytes($"<bodyguard><body{delimiter}>");

        await Assert.That(PagefindIgnoreInjector.TryInject(input, out var output)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo($"<bodyguard><body {IgnoreAttribute}{delimiter}>");
    }

    /// <summary><c>TryInject</c> ignores <c>&lt;body</c>-prefixed text that is not the body tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryInjectIgnoresNonBodyTagLookalike()
    {
        // "<bodysuit" must not match; the real <body> further along must.
        byte[] input = [.. "<html><p>&lt;bodysuit&gt;</p><body><h1>x</h1></body></html>"u8];
        var changed = PagefindIgnoreInjector.TryInject(input, out var output);
        await Assert.That(changed).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output)).Contains(IgnoredBodyTag);
    }

    /// <summary><c>MatchesPrefix</c> matches on any prefix and normalizes backslashes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MatchesPrefixMatchesAndNormalizes()
    {
        byte[][] prefixes = [[.. "api/"u8], [.. "changelog/"u8]];
        await Assert.That(PagefindIgnoreInjector.MatchesPrefix("api/ReactiveUI/index.html", prefixes)).IsTrue();
        await Assert.That(PagefindIgnoreInjector.MatchesPrefix("api\\ReactiveUI\\index.html", prefixes)).IsTrue();
        await Assert.That(PagefindIgnoreInjector.MatchesPrefix("changelog/v1.html", prefixes)).IsTrue();
        await Assert.That(PagefindIgnoreInjector.MatchesPrefix("documentation/intro.html", prefixes)).IsFalse();
        await Assert.That(PagefindIgnoreInjector.MatchesPrefix("api/index.html", [])).IsFalse();
        await Assert.That(PagefindIgnoreInjector.MatchesPrefix("api/index.html", null!)).IsFalse();
    }

    /// <summary>Generated paths match the normalized UTF-8 prefix model, including partial-byte prefixes and long paths.</summary>
    /// <param name="cancellationToken">Cancellation for generating paths.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PathMatchesTheNormalizedUtf8Model(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 850], Gen.Int[0, 20], Gen.Bool, Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (length, cut, usesBackslashes, shouldMatch) = sample;
                var separator = usesBackslashes ? '\\' : '/';
                var path = $"api{separator}😀{separator}{new string('é', length)}.html";
                var normalized = Encoding.UTF8.GetBytes(path.Replace('\\', '/'));
                var prefix = shouldMatch ? normalized[..Math.Min(cut, normalized.Length)] : [.. "docs/"u8];

                return PagefindIgnoreInjector.MatchesPrefix(path, [[.. "notes/"u8], prefix]) == shouldMatch;
            },
            iter: 256);

    /// <summary>A root path with or without its final separator yields the same child offset.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NormalizedRootLength_OptionalTrailingSeparator_UsesSameOffset()
    {
        using TempDir directory = new();
        var rootWithSeparator = directory.Root + Path.DirectorySeparatorChar;
        var rootLength = PagefindIgnoreInjector.NormalizedRootLength(directory.Root);

        await Assert.That(rootLength).IsEqualTo(rootWithSeparator.Length);
        await Assert.That(PagefindIgnoreInjector.NormalizedRootLength(rootWithSeparator)).IsEqualTo(rootLength);
        await Assert.That(PagefindIgnoreInjector.RelativePathMatches(directory.Root, rootLength, [[.. "api/"u8]])).IsFalse();
    }

    /// <summary><c>InjectAsync</c> rewrites only the files under a matching prefix and returns the count.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InjectAsyncRewritesOnlyMatchingFiles()
    {
        const int excludedPageCount = 2;
        using TempDir dir = new();
        WriteFile(dir.Root, IndexFileName, "<html><body><h1>Home</h1></body></html>");
        WriteFile(dir.Root, Path.Combine("documentation", "intro.html"), "<html><body><h1>Intro</h1></body></html>");
        WriteFile(
            dir.Root,
            Path.Combine("api", "ReactiveUI", IndexFileName),
            "<html><body><h1>ReactiveUI</h1></body></html>");
        WriteFile(
            dir.Root,
            Path.Combine("api", "DynamicData", IndexFileName),
            "<html><body class=\"a\"><h1>DynamicData</h1></body></html>");

        var modified = await PagefindIgnoreInjector.InjectAsync(
            new(dir.Root),
            [[.. "api/"u8]],
            NullLogger.Instance,
            CancellationToken.None);

        await Assert.That(modified).IsEqualTo(excludedPageCount);
        await Assert.That(ReadFile(dir.Root, IndexFileName)).DoesNotContain(IgnoreAttribute);
        await Assert.That(ReadFile(dir.Root, Path.Combine("documentation", "intro.html")))
            .DoesNotContain(IgnoreAttribute);
        await Assert.That(ReadFile(dir.Root, Path.Combine("api", "ReactiveUI", IndexFileName)))
            .Contains(IgnoredBodyTag);
        await Assert.That(ReadFile(dir.Root, Path.Combine("api", "DynamicData", IndexFileName)))
            .Contains("<body data-pagefind-ignore class=\"a\">");
    }

    /// <summary><c>InjectAsync</c> with no prefixes is a no-op returning zero.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InjectAsyncEmptyPrefixesIsNoOp()
    {
        using TempDir dir = new();
        WriteFile(dir.Root, Path.Combine("api", ApiFileName), "<html><body><h1>x</h1></body></html>");
        var modified =
            await PagefindIgnoreInjector.InjectAsync(new(dir.Root), [], NullLogger.Instance, CancellationToken.None);
        await Assert.That(modified).IsEqualTo(0);
        await Assert.That(ReadFile(dir.Root, Path.Combine("api", ApiFileName))).DoesNotContain(IgnoreAttribute);
    }

    /// <summary><c>InjectAsync</c> on a missing site root returns zero rather than throwing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InjectAsyncMissingRootReturnsZero()
    {
        var missing = Path.Combine(
            Path.GetTempPath(),
            $"smkd-pf-missing-{Guid.NewGuid():N}");
        var modified = await PagefindIgnoreInjector.InjectAsync(
            new(missing),
            [[.. "api/"u8]],
            NullLogger.Instance,
            CancellationToken.None);
        await Assert.That(modified).IsEqualTo(0);
    }

    /// <summary><c>InjectAsync</c> is idempotent across repeated runs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InjectAsyncIsIdempotentAcrossRuns()
    {
        using TempDir dir = new();
        WriteFile(dir.Root, Path.Combine("api", ApiFileName), "<html><body><h1>x</h1></body></html>");
        byte[][] prefixes = [[.. "api/"u8]];

        var first = await PagefindIgnoreInjector.InjectAsync(
            new(dir.Root),
            prefixes,
            NullLogger.Instance,
            CancellationToken.None);
        var second =
            await PagefindIgnoreInjector.InjectAsync(
                new(dir.Root),
                prefixes,
                NullLogger.Instance,
                CancellationToken.None);

        await Assert.That(first).IsEqualTo(1);
        await Assert.That(second).IsEqualTo(0);
        var html = ReadFile(dir.Root, Path.Combine("api", ApiFileName));
        await Assert.That(CountOccurrences(html, IgnoreAttribute)).IsEqualTo(1);
    }

    /// <summary><c>InjectAsync</c> rejects an empty site root.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InjectAsyncEmptyRootThrows()
    {
        static Task Invoke() => PagefindIgnoreInjector.InjectAsync(
            new(string.Empty),
            [[.. "api/"u8]],
            NullLogger.Instance,
            CancellationToken.None);

        await Assert.That(Invoke).Throws<ArgumentException>();
    }

    /// <summary>Writes <paramref name="content"/> to <paramref name="relativePath"/> under <paramref name="root"/>, creating directories.</summary>
    /// <param name="root">Scratch root.</param>
    /// <param name="relativePath">Path relative to <paramref name="root"/>.</param>
    /// <param name="content">File contents.</param>
    private static void WriteFile(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, relativePath);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>Reads <paramref name="relativePath"/> under <paramref name="root"/>.</summary>
    /// <param name="root">Scratch root.</param>
    /// <param name="relativePath">Path relative to <paramref name="root"/>.</param>
    /// <returns>File contents.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string ReadFile(string root, string relativePath) =>
        File.ReadAllText(Path.Combine(root, relativePath));

    /// <summary>Counts non-overlapping occurrences of <paramref name="needle"/> in <paramref name="haystack"/>.</summary>
    /// <param name="haystack">Text to scan.</param>
    /// <param name="needle">Substring to count.</param>
    /// <returns>Occurrence count.</returns>
    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        for (var index = 0; (index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0; index += needle.Length)
        {
            count++;
        }

        return count;
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class TempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempDir"/> class.</summary>
        public TempDir()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                $"smkd-pf-inject-{Guid.NewGuid():N}");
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
