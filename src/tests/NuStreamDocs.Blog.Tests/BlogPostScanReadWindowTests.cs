// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using CsCheck;
using Microsoft.Win32.SafeHandles;
using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Checks that read window boundaries do not alter post metadata or excerpts.</summary>
public class BlogPostScanReadWindowTests
{
    /// <summary>Generated prefix lengths, line endings, BOM and excerpt endings preserve the parsed model.</summary>
    /// <param name="cancellationToken">Cancels the source writes and generated checks.</param>
    /// <returns>Generated disk fixture checks.</returns>
    [Test]
    public Task GeneratedPostsPreserveMetadataAndExcerpt(CancellationToken cancellationToken)
    {
        const int MaximumPadding = 14 * 1024;
        const int Samples = 64;
        return Gen.Select(Gen.Int[0, MaximumPadding], Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            (padding, useHeader, useBom, useCrLf, hasFinalNewline) =>
                CheckGeneratedPostAsync(padding, useHeader, useBom, useCrLf, hasFinalNewline, cancellationToken),
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>The excerpt strips a trailing space even when the generated suffix is empty.</summary>
    /// <param name="cancellationToken">Cancels writing the fixture.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyPaddingDoesNotPreserveTrailingExcerptSpace(CancellationToken cancellationToken)
    {
        var matches = await CheckGeneratedPostAsync(0, false, true, true, true, cancellationToken);
        await Assert.That(matches).IsTrue();
    }

    /// <summary>An excerpt without a newline can end exactly at a full read window.</summary>
    /// <param name="length">Bytes of the unterminated excerpt.</param>
    /// <param name="cancellationToken">Cancels writing the fixture.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(2048)]
    [Arguments(4096)]
    public async Task FullWindowWithoutNewline(int length, CancellationToken cancellationToken)
    {
        using ScratchPost fixture = new();
        var text = new string('x', length);
        await File.WriteAllTextAsync(fixture.Path, text, cancellationToken);

        var post = BlogPostScanner.Scan(fixture.Root, fixture.Root)[0];
        await Assert.That(Encoding.UTF8.GetString(post.Excerpt)).IsEqualTo(text);
    }

    /// <summary>An unseekable source supports short and extended reads, including its final unterminated line.</summary>
    /// <param name="length">Length of the expected excerpt.</param>
    /// <param name="cancellationToken">Cancels writing the fixture.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(32)]
    [Arguments(2300)]
    public async Task ReadsAndClosesAnUnseekableHandle(int length, CancellationToken cancellationToken)
    {
        const int PipeCapacity = 8192;
        await using var source = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None, PipeCapacity);
        var text = new string('x', length);
        await using (var writer = new AnonymousPipeClientStream(PipeDirection.Out, source.ClientSafePipeHandle))
        {
            await writer.WriteAsync(Encoding.UTF8.GetBytes($"---\nTitle: Pipe post\n---\n{text}"), cancellationToken);
        }

        // Keep the pipe handle referenced while the scanner owns a borrowed file-handle wrapper.
        SafeHandleMarshaller<SafePipeHandle>.ManagedToUnmanagedIn pipeHandle = new();
        (byte[] Title, byte[] Excerpt, bool Closed) result;
        try
        {
            pipeHandle.FromManaged(source.SafePipeHandle);
            using var handle = new SafeFileHandle(pipeHandle.ToUnmanaged(), ownsHandle: false);
            var (fields, excerpt) = BlogPostScanner.ReadPostContents(handle);
            result = (fields.Title, excerpt, handle.IsClosed);
        }
        finally
        {
            pipeHandle.Free();
        }

        await Assert.That(result.Closed).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(result.Title)).IsEqualTo("Pipe post");
        await Assert.That(Encoding.UTF8.GetString(result.Excerpt)).IsEqualTo(text);
    }

    /// <summary>A large unclosed header is treated as body text only after resolving the missing closing fence.</summary>
    /// <param name="cancellationToken">Cancels writing the fixture.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LongUnclosedHeaderFallsBackToBody(CancellationToken cancellationToken)
    {
        const int Padding = 10 * 1024;
        using ScratchPost fixture = new();
        await File.WriteAllTextAsync(fixture.Path, $"---\nTitle: not a header\n#{new string('x', Padding)}", cancellationToken);

        var post = BlogPostScanner.Scan(fixture.Root, fixture.Root)[0];
        await Assert.That(Encoding.UTF8.GetString(post.Title)).IsEqualTo("Window Post");
        await Assert.That(Encoding.UTF8.GetString(post.Excerpt)).IsEqualTo("Title: not a header");
    }

    /// <summary>Partial bytes are decisive only when they rule out or fully delimit frontmatter.</summary>
    /// <param name="prefix">Available source text.</param>
    /// <param name="hasKnownBoundary">Whether the header boundary has been resolved.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("-", false)]
    [Arguments("ordinary text", true)]
    [Arguments("---", false)]
    [Arguments("---\n---", false)]
    [Arguments("---\n---\n", true)]
    public async Task SeparatesIncompleteAndCompleteFrontmatter(string prefix, bool hasKnownBoundary)
    {
        var result = WyamFrontmatterReader.TryLocateHeader(Encoding.UTF8.GetBytes(prefix), false, out _, out _);
        await Assert.That(result).IsEqualTo(hasKnownBoundary);
    }

    /// <summary>Writes a generated post and compares all fields affected by its read window.</summary>
    /// <param name="padding">Bytes to place before or within the excerpt.</param>
    /// <param name="useHeader">Whether to generate frontmatter.</param>
    /// <param name="useBom">Whether to write a UTF-8 BOM.</param>
    /// <param name="useCrLf">Whether to write CRLF line endings.</param>
    /// <param name="hasFinalNewline">Whether the excerpt ends in a newline.</param>
    /// <param name="cancellationToken">Cancels writing the fixture.</param>
    /// <returns>True when metadata and excerpt match the generated post's model.</returns>
    private static async Task<bool> CheckGeneratedPostAsync(
        int padding,
        bool useHeader,
        bool useBom,
        bool useCrLf,
        bool hasFinalNewline,
        CancellationToken cancellationToken)
    {
        using ScratchPost fixture = new();
        var newline = useCrLf ? "\r\n" : "\n";
        var text = new string('x', padding);
        var header = useHeader ? $"---{newline}Title: 'Café notes'{newline}Padding: {text}{newline}---{newline}" : string.Empty;
        var excerpt = useHeader ? "Résumé for the release." : $"Résumé {text}";
        var contents = $"{header}# Heading{newline}{newline}{excerpt}{(hasFinalNewline ? newline : string.Empty)}";
        await File.WriteAllTextAsync(fixture.Path, contents, new UTF8Encoding(useBom), cancellationToken);

        var post = BlogPostScanner.Scan(fixture.Root, fixture.Root)[0];
        return Encoding.UTF8.GetString(post.Title) == (useHeader ? "Café notes" : "Window Post")
            && Encoding.UTF8.GetString(post.Excerpt) == excerpt.TrimEnd(' ');
    }

    /// <summary>Owns a temporary directory containing one post.</summary>
    private sealed class ScratchPost : IDisposable
    {
        /// <summary>One dated source file with a filename-derived fallback title.</summary>
        private const string FixtureName = "2026-04-01-window-post.md";

        /// <summary>Initializes a new instance of the <see cref="ScratchPost"/> class.</summary>
        public ScratchPost()
        {
            Root = Directory.CreateTempSubdirectory("smkd-blog-read-window-").FullName;
            Path = System.IO.Path.Combine(Root, FixtureName);
        }

        /// <summary>Gets the temporary post directory.</summary>
        public string Root { get; }

        /// <summary>Gets the source file path.</summary>
        public string Path { get; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => Directory.Delete(Root, true);
    }
}
