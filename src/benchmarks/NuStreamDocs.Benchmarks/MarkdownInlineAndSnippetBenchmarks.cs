// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.MarkdownExtensions.CaretTilde;
using NuStreamDocs.MarkdownExtensions.CriticMarkup;
using NuStreamDocs.MarkdownExtensions.InlineHilite;
using NuStreamDocs.MarkdownExtensions.MdInHtml;
using NuStreamDocs.MarkdownExtensions.Snippets;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures extension rewrites and their no-marker controls using an already allocated output writer.</summary>
[DebuggerDisplay("MarkdownInlineAndSnippetBenchmarks: WithMarkup={WithMarkup}")]
[ShortRunJob]
[MemoryDiagnoser]
public class MarkdownInlineAndSnippetBenchmarks
{
    /// <summary>Number of representative blocks in a fixture page.</summary>
    private const int Repetitions = 32;

    /// <summary>Maximum output reserved for the fixture pages.</summary>
    private const int OutputCapacity = 16 * 1024;

    /// <summary>Plugin that expands paired caret and tilde markers.</summary>
    private readonly CaretTildePlugin _caretTilde = new();

    /// <summary>Plugin that expands editing markup.</summary>
    private readonly CriticMarkupPlugin _criticMarkup = new();

    /// <summary>Plugin that annotates language-tagged inline code.</summary>
    private readonly InlineHilitePlugin _inlineHilite = new();

    /// <summary>Plugin that exposes Markdown inside an HTML block.</summary>
    private readonly MdInHtmlPlugin _markdownInHtml = new();

    /// <summary>Destination provisioned before timing to isolate allocations inside the transforms.</summary>
    private readonly ArrayBufferWriter<byte> _output = new(OutputCapacity);

    /// <summary>Input for the paired-marker transform.</summary>
    private byte[] _caretSource = [];

    /// <summary>Input for the editing-markup transform.</summary>
    private byte[] _criticSource = [];

    /// <summary>Input for the inline-code transform.</summary>
    private byte[] _highlightSource = [];

    /// <summary>Input for the HTML block transform.</summary>
    private byte[] _htmlSource = [];

    /// <summary>Input for the local include transform.</summary>
    private byte[] _snippetSource = [];

    /// <summary>Temporary root for local include content.</summary>
    private DirectoryPath _snippetRoot;

    /// <summary>Plugin configured to look up the benchmark's local files only.</summary>
    private SnippetsPlugin _snippets = null!;

    /// <summary>Gets or sets a value indicating whether the fixture contains active markers.</summary>
    [Params(false, true)]
    public bool WithMarkup { get; set; }

    /// <summary>Gets the literal block shared by the no-marker controls.</summary>
    private static ReadOnlySpan<byte> PlainBlock => "<section>Start with a plain paragraph and `literal code`.\nFollow it with an example.</section>\n\n"u8;

    /// <summary>Creates local snippet fixtures and verifies every transform against independently expected bytes.</summary>
    /// <returns>A task tracking fixture setup.</returns>
    [GlobalSetup]
    public async ValueTask SetupAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        _snippetRoot = directory.FullName;
        var token = CancellationToken.None;
        await File.WriteAllTextAsync(_snippetRoot / "example.md", "Start of the example.\n--8<-- \"part.md\"\n", token).ConfigureAwait(false);
        await File.WriteAllTextAsync(_snippetRoot / "part.md", "A nested **Markdown** fragment.\n", token).ConfigureAwait(false);
        _snippets = new(_snippetRoot);

        _caretSource = CreateFixture(
            _caretTilde,
            "Use H~2~O and E=mc^2^; mark ~~old~~, ^^new^^, and keep `x^2^`.\n\n"u8,
            "Use H<sub>2</sub>O and E=mc<sup>2</sup>; mark <del>old</del>, <ins>new</ins>, and keep `x^2^`.\n\n"u8);
        _criticSource = CreateFixture(
            _criticMarkup,
            "Edit {--first--}, {++second++}, {~~old~>new~~}, and `leave {==code==}`.\n{==focus==} {>>question<<}\n\n"u8,
            "Edit <del>first</del>, <ins>second</ins>, <del>old</del><ins>new</ins>, and `leave {==code==}`.\n<mark>focus</mark> <span class=\"critic comment\">question</span>\n\n"u8);
        _highlightSource = CreateFixture(
            _inlineHilite,
            "Try `#!csharp value < 7 && true` and ``#!text a`b``. Keep `ordinary` code.\n\n"u8,
            "Try <code class=\"highlight language-csharp\">value &lt; 7 &amp;&amp; true</code> and <code class=\"highlight language-text\">a`b</code>. Keep `ordinary` code.\n\n"u8);
        _htmlSource = CreateFixture(
            _markdownInHtml,
            "<section class=\"notice\" markdown=\"block\"><section>**Nested**</section> and *outer*.</section>\n\n"u8,
            "<section class=\"notice\">\n\n<section>**Nested**</section> and *outer*.\n\n</section>\n\n"u8);
        _snippetSource = CreateFixture(
            _snippets,
            "An include follows.\n--8<-- \"example.md\"\n--8<-- \"missing.md\"\n\n"u8,
            "An include follows.\nStart of the example.\nA nested **Markdown** fragment.\n--8<-- \"missing.md\"\n\n"u8);
    }

    /// <summary>Removes local include fixtures.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        if (!_snippetRoot.IsEmpty && Directory.Exists(_snippetRoot.Value))
        {
            Directory.Delete(_snippetRoot.Value, true);
        }
    }

    /// <summary>Renders paired caret and tilde markers.</summary>
    /// <returns>Rewritten UTF-8 Markdown bytes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public ReadOnlyMemory<byte> CaretTilde() => Rewrite(_caretTilde, _caretSource);

    /// <summary>Renders editing markup and preserves inline code spans.</summary>
    /// <returns>Rewritten UTF-8 Markdown bytes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public ReadOnlyMemory<byte> CriticMarkup() => Rewrite(_criticMarkup, _criticSource);

    /// <summary>Renders language-tagged inline code and escapes its content.</summary>
    /// <returns>Rewritten UTF-8 Markdown bytes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public ReadOnlyMemory<byte> InlineHilite() => Rewrite(_inlineHilite, _highlightSource);

    /// <summary>Opens a nested HTML block to Markdown rendering.</summary>
    /// <returns>Rewritten UTF-8 Markdown bytes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public ReadOnlyMemory<byte> MdInHtml() => Rewrite(_markdownInHtml, _htmlSource);

    /// <summary>Expands local file includes, including a nested include and a missing target.</summary>
    /// <returns>Rewritten UTF-8 Markdown bytes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public ReadOnlyMemory<byte> SnippetExpansion() => Rewrite(_snippets, _snippetSource);

    /// <summary>Builds a page containing the requested UTF-8 block in source order.</summary>
    /// <param name="block">Repeated fragment.</param>
    /// <returns>UTF-8 page bytes.</returns>
    private static byte[] Repeat(ReadOnlySpan<byte> block)
    {
        var bytes = new byte[block.Length * Repetitions];
        for (var i = 0; i < Repetitions; i++)
        {
            block.CopyTo(bytes.AsSpan(i * block.Length));
        }

        return bytes;
    }

    /// <summary>Builds a fixture and checks its gate and complete output.</summary>
    /// <param name="plugin">Extension under test.</param>
    /// <param name="input">Source with a marker.</param>
    /// <param name="expected">Exact rewritten bytes for the source block.</param>
    /// <returns>The verified page input.</returns>
    /// <exception cref="InvalidOperationException">The gate, rendered bytes, or provisioned capacity does not match the fixture.</exception>
    private byte[] CreateFixture(IPagePreRenderPlugin plugin, ReadOnlySpan<byte> input, ReadOnlySpan<byte> expected)
    {
        var source = Repeat(WithMarkup ? input : PlainBlock);
        var output = Rewrite(plugin, source);
        if (plugin.NeedsRewrite(source) != WithMarkup
            || !output.Span.SequenceEqual(Repeat(WithMarkup ? expected : PlainBlock))
            || _output.Capacity != OutputCapacity)
        {
            throw new InvalidOperationException("Unexpected Markdown extension fixture output.");
        }

        return source;
    }

    /// <summary>Runs the normal pre-render entry point with a fresh logical destination.</summary>
    /// <param name="plugin">Extension under test.</param>
    /// <param name="source">UTF-8 input page.</param>
    /// <returns>The newly written output, valid until this writer is reused.</returns>
    private ReadOnlyMemory<byte> Rewrite(IPagePreRenderPlugin plugin, byte[] source)
    {
        _output.ResetWrittenCount();
        PagePreRenderContext context = new("page.md", source, _output);
        plugin.PreRender(in context);
        return _output.WrittenMemory;
    }
}
