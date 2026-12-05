// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.Tests;

/// <summary>Tests reference-link label normalization.</summary>
public sealed class LinkReferenceRewriterTests
{
    /// <summary>Every rewrite interface resolves generated equivalent labels to the first visible definition.</summary>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void GeneratedReferencesFollowTheFirstVisibleDefinition()
    {
        const int Samples = 128;
        const int MaxPartLength = 16;
        var word = Gen.String[Gen.Char['a', 'z'], 1, MaxPartLength];
        Gen.Select(word, word, Gen.OneOf(" ", "   ", "\t"), Gen.OneOf(string.Empty, "title", "文档"), Gen.Bool)
            .Sample(
                static (left, right, space, title, image) =>
                {
                    var label = $"{left} {right}";
                    var variant = $"{left.ToUpperInvariant()}{space}{right.ToUpperInvariant()}";
                    var url = $"/{right}/{left}";
                    var suffix = title.Length == 0 ? string.Empty : $" \"{title}\"";
                    var marker = image ? "!" : string.Empty;
                    var protectedText = $"`[{variant}]` [unknown]({url})\n```md\n[{label}]: /fake\n[{variant}]\n```\n";
                    var source = $"{protectedText}{marker}[full][{variant}], {marker}[{variant}][], {marker}[{variant}] [unbound]\n[{label}]: {url}{suffix}\n[{variant}]: /ignored\n";
                    var expected = $"{protectedText}{marker}[full]({url}{suffix}), {marker}[{variant}]({url}{suffix}), {marker}[{variant}]({url}{suffix}) [unbound]\n";
                    var bytes = Encoding.UTF8.GetBytes(source);
                    var expectedBytes = Encoding.UTF8.GetBytes(expected);
                    ArrayBufferWriter<byte> writer = new();
                    LinkReferenceRewriter.Rewrite(bytes, writer);
                    PageBuilderRental rental = default;
                    try
                    {
                        return writer.WrittenSpan.SequenceEqual(expectedBytes)
                            && LinkReferenceRewriter.Rewrite(bytes).AsSpan().SequenceEqual(expectedBytes)
                            && LinkReferenceRewriter.TryRewriteToRental(bytes, ref rental)
                            && rental.Writer.WrittenSpan.SequenceEqual(expectedBytes);
                    }
                    finally
                    {
                        rental.Dispose();
                    }
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
    }

    /// <summary>Literal markers do not rent a writer or change a supplied writer.</summary>
    /// <param name="source">Markdown without a usable reference definition.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("Plain Markdown")]
    [Arguments("Prose [guide]: /literal\n")]
    [Arguments("~~~markdown\r\n[guide]: /literal\r\n~~~\r\n")]
    public async Task LiteralMarkersLeaveTheRentalUntouched(string source)
    {
        var bytes = Encoding.UTF8.GetBytes(source);
        PageBuilderRental empty = default;
        var rentedForLiteral = LinkReferenceRewriter.TryRewriteToRental(bytes, ref empty);
        var remainedEmpty = empty == default;
        empty.Dispose();

        var existing = PageBuilderPool.Rent();
        try
        {
            var writer = existing.Writer;
            writer.Write("prefix"u8);
            var rewrote = LinkReferenceRewriter.TryRewriteToRental(bytes, ref existing);

            await Assert.That(rentedForLiteral).IsFalse();
            await Assert.That(remainedEmpty).IsTrue();
            await Assert.That(rewrote).IsFalse();
            await Assert.That(ReferenceEquals(existing.Writer, writer)).IsTrue();
            await Assert.That(writer.WrittenSpan.SequenceEqual("prefix"u8)).IsTrue();
        }
        finally
        {
            existing.Dispose();
        }
    }

    /// <summary>A usable definition appends to the supplied writer without replacing it.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task DefinitionsAppendToAnExistingRental()
    {
        var rental = PageBuilderPool.Rent();
        try
        {
            var writer = rental.Writer;
            writer.Write("prefix:"u8);
            var rewrote = LinkReferenceRewriter.TryRewriteToRental("[one][guide]\n[guide]: /manual\n"u8, ref rental);

            await Assert.That(rewrote).IsTrue();
            await Assert.That(ReferenceEquals(rental.Writer, writer)).IsTrue();
            await Assert.That(writer.WrittenSpan.SequenceEqual("prefix:[one](/manual)\n"u8)).IsTrue();
        }
        finally
        {
            rental.Dispose();
        }
    }

    /// <summary>The writer overload requires a destination rather than taking a rental.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task WriterOverloadRequiresADestination() =>
        await Assert.That(static () => LinkReferenceRewriter.Rewrite("[label]: /manual\n"u8, null!)).Throws<ArgumentNullException>();

    /// <summary>Distinct labels with the same hash keep their own definitions.</summary>
    /// <param name="collidingLabel">Non-equivalent label with the hash of <c>guide</c>.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("guidekohaguo")]
    [Arguments("referencezfyahpa")]
    public async Task Rewrite_ResolvesDistinctLabelsThatShareAHash(string collidingLabel)
    {
        var source = Encoding.UTF8.GetBytes(
            $"[one][guide] and [two][{collidingLabel}]\n\n[guide]: /start\n[{collidingLabel}]: /other\n");

        var result = LinkReferenceRewriter.Rewrite(source);

        await Assert.That(Encoding.UTF8.GetString(result)).IsEqualTo("[one](/start) and [two](/other)\n\n");
    }

    /// <summary>Label matching preserves case folding across scratch-buffer sizes.</summary>
    /// <param name="length">Label length in bytes.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments(255)]
    [Arguments(256)]
    [Arguments(257)]
    [Arguments(4096)]
    public async Task Rewrite_NormalizesLabelsAcrossBufferSizes(int length)
    {
        var reference = new string('A', length);
        var definition = new string('a', length);
        var source = Encoding.UTF8.GetBytes($"[text][{reference}]\n[{definition}]: /guide\n");

        var result = LinkReferenceRewriter.Rewrite(source);

        await Assert.That(Encoding.UTF8.GetString(result)).IsEqualTo("[text](/guide)\n");
    }

    /// <summary>Labels match regardless of ASCII case, whitespace run length, and whitespace kind.</summary>
    /// <param name="reference">Label used at the reference site.</param>
    /// <param name="definition">Label used at the definition.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("Foo Bar", "foo bar")]
    [Arguments("foo   bar", "FOO BAR")]
    [Arguments("foo\tbar", "foo bar")]
    [Arguments("foo bar", "  foo \t bar  ")]
    [Arguments("Ünï", "Ünï")]
    [Arguments("Ünï  Çode", "Ünï Çode")]
    public async Task Rewrite_MatchesEquivalentLabels(string reference, string definition)
    {
        var source = Encoding.UTF8.GetBytes($"[text][{reference}]\n\n[{definition}]: /guide\n");

        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(source));

        await Assert.That(result).IsEqualTo("[text](/guide)\n\n");
    }

    /// <summary>Case folding covers ASCII only, so labels that differ in non-ASCII case stay unresolved.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task Rewrite_DoesNotFoldNonAsciiCase()
    {
        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite("[text][Ünï]\n\n[ünï]: /guide\n"u8));

        await Assert.That(result).IsEqualTo("[text][Ünï]\n\n");
    }

    /// <summary>A label that differs by more than case and whitespace stays unresolved.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task Rewrite_LeavesUnmatchedLabelUnresolved()
    {
        var source = "[text][foobar]\n\n[foo bar]: /guide\n"u8;

        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(source));

        await Assert.That(result).IsEqualTo("[text][foobar]\n\n");
    }

    /// <summary>The first definition of a label wins.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task Rewrite_FirstDefinitionWins()
    {
        var source = "[text][a]\n\n[A]: /first\n[a]: /second\n"u8;

        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(source));

        await Assert.That(result).IsEqualTo("[text](/first)\n\n");
    }

    /// <summary>Definitions with and without titles emit the title only when present.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task Rewrite_EmitsTitleOnlyWhenPresent()
    {
        var source = "[a][x] [b][y] [c][z]\n\n[x]: /one \"T1\"\n[y]: /two\n[z]: /three ()\n"u8;

        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(source));

        await Assert.That(result).IsEqualTo("[a](/one \"T1\") [b](/two) [c](/three)\n\n");
    }

    /// <summary>Many definitions resolve correctly when they outgrow the initial table size.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task Rewrite_ResolvesManyDefinitions()
    {
        const int count = 300;
        StringBuilder markdown = new();
        StringBuilder expected = new();
        for (var i = 0; i < count; i++)
        {
            _ = markdown.Append("[t][L").Append(i).Append("] ");
            _ = expected.Append("[t](/u").Append(i).Append(") ");
        }

        _ = markdown.Append("\n\n");
        _ = expected.Append("\n\n");
        for (var i = 0; i < count; i++)
        {
            _ = markdown.Append("[l").Append(i).Append("]: /u").Append(i).Append('\n');
        }

        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(Encoding.UTF8.GetBytes(markdown.ToString())));

        await Assert.That(result).IsEqualTo(expected.ToString());
    }

    /// <summary>
    /// A reference link that sits inside, or holds, another link is written with a space before its href; every other reference link is not.
    /// References inside the label of a reference link are resolved.
    /// </summary>
    /// <param name="source">Markdown source.</param>
    /// <param name="expected">Expected rewritten source.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("[a [l][r]](u)\n\n[r]: /r\n", "[a [l]( /r)](u)\n\n")]
    [Arguments("[a [r] b](u)\n\n[r]: /r\n", "[a [r]( /r) b](u)\n\n")]
    [Arguments("[a [r][] b](u)\n\n[r]: /r \"t\"\n", "[a [r]( /r \"t\") b](u)\n\n")]
    [Arguments("[a [l](m) b][r]\n\n[r]: /r\n", "[a [l](m) b]( /r)\n\n")]
    [Arguments("[a [k](j) [l][r]](u)\n\n[r]: /r\n", "[a [k](j) [l]( /r)](u)\n\n")]
    [Arguments("[a](b) [l][r]\n\n[r]: /r\n", "[a](b) [l](/r)\n\n")]
    [Arguments("[l][r] then [a](b)\n\n[r]: /r\n", "[l](/r) then [a](b)\n\n")]
    [Arguments("[a [r] b][s]\n\n[r]: /r\n[s]: /s\n", "[a [r]( /r) b]( /s)\n\n", DisplayName = "shortcut reference in full reference")]
    [Arguments("[a [r] b][]\n\n[a [r] b]: /s\n[r]: /r\n", "[a [r]( /r) b]( /s)\n\n", DisplayName = "shortcut reference in collapsed reference")]
    [Arguments("[a [r] b]\n\n[a [r] b]: /s\n[r]: /r\n", "[a [r]( /r) b]( /s)\n\n", DisplayName = "shortcut reference in shortcut reference")]
    [Arguments("[a [r][] b][s]\n\n[r]: /r\n[s]: /s\n", "[a [r]( /r) b]( /s)\n\n", DisplayName = "collapsed reference in full reference")]
    [Arguments("[a [l][r] b][s]\n\n[r]: /r\n[s]: /s\n", "[a [l]( /r) b]( /s)\n\n", DisplayName = "full reference in full reference")]
    [Arguments("[[r]][s]\n\n[r]: /r\n[s]: /s\n", "[[r]( /r)]( /s)\n\n", DisplayName = "label made of one reference")]
    [Arguments("[a [r] b [q] c][s]\n\n[r]: /r\n[q]: /q\n[s]: /s\n", "[a [r]( /r) b [q]( /q) c]( /s)\n\n", DisplayName = "two references")]
    [Arguments("[a [r] [l](m) b][s]\n\n[r]: /r\n[s]: /s\n", "[a [r]( /r) [l](m) b]( /s)\n\n", DisplayName = "reference next to inline link")]
    [Arguments("[a [b [r] c] d][s]\n\n[b [r] c]: /b\n[r]: /r\n[s]: /s\n", "[a [b [r]( /r) c]( /b) d]( /s)\n\n", DisplayName = "reference in reference in reference")]
    [Arguments("[a [r] b][s]\n\n[r]: /r \"t\"\n[s]: /s \"u\"\n", "[a [r]( /r \"t\") b]( /s \"u\")\n\n", DisplayName = "titles")]
    [Arguments("[a [u] b][s]\n\n[s]: /s\n", "[a [u] b](/s)\n\n", DisplayName = "undefined inner reference")]
    [Arguments("[a `[r]` b][s]\n\n[r]: /r\n[s]: /s\n", "[a `[r]` b](/s)\n\n", DisplayName = "inner reference in code span")]
    [Arguments("[a [r] b][u]\n\n[r]: /r\n", "[a [r](/r) b][u]\n\n", DisplayName = "undefined outer reference")]
    [Arguments("[a [r] b][s]\n\n[r]: /r\n[s]: /s\n\n[r] then [a] [r]\n", "[a [r]( /r) b]( /s)\n\n\n[r](/r) then [a] [r](/r)\n", DisplayName = "references after the link stay plain")]
    [Arguments("![a [r] b][s]\n\n[r]: /r\n[s]: /s\n", "![a [r] b](/s)\n\n", DisplayName = "image alt text stays as written")]
    public async Task Rewrite_MarksReferenceLinksThatNestWithInlineLinks(string source, string expected)
    {
        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(Encoding.UTF8.GetBytes(source)));

        await Assert.That(result).IsEqualTo(expected);
    }

    /// <summary>Reference labels nested past the depth limit are copied as written.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task Rewrite_StopsResolvingLabelsPastTheDepthLimit()
    {
        const int levels = 40;
        const int resolvedLevels = 33;
        var text = new string[levels + 1];
        text[0] = "x";
        for (var i = 1; i <= levels; i++)
        {
            text[i] = $"[{text[i - 1]}]";
        }

        StringBuilder markdown = new();
        _ = markdown.Append(text[levels]).Append("\n\n");
        for (var i = 0; i < levels; i++)
        {
            _ = markdown.Append('[').Append(text[i]).Append("]: /u").Append(i).Append('\n');
        }

        StringBuilder expected = new();
        for (var i = 1; i <= resolvedLevels; i++)
        {
            _ = expected.Append('[');
        }

        _ = expected.Append(text[levels - resolvedLevels]);
        for (var i = resolvedLevels; i >= 1; i--)
        {
            _ = expected.Append("]( /u").Append(levels - i).Append(')');
        }

        _ = expected.Append("\n\n");

        var result = Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(Encoding.UTF8.GetBytes(markdown.ToString())));

        await Assert.That(result).IsEqualTo(expected.ToString());
    }

    /// <summary>The writer overload produces the same output as the array overload.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task Rewrite_WriterOverloadMatchesArrayOverload()
    {
        var source = "[text][a]\n\n[a]: /guide \"Title\"\n"u8.ToArray();
        ArrayBufferWriter<byte> writer = new();

        LinkReferenceRewriter.Rewrite(source, writer);

        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(source)));
    }

    /// <summary>Returning the scratch buffer does not invalidate the returned array.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_ReturnedArraySurvivesAnotherRewrite()
    {
        var first = LinkReferenceRewriter.Rewrite("[first]\n\n[first]: /one\n"u8);
        var second = LinkReferenceRewriter.Rewrite("[other]\n\n[other]: /two\n"u8);

        await Assert.That(Encoding.UTF8.GetString(first)).IsEqualTo("[first](/one)\n\n");
        await Assert.That(Encoding.UTF8.GetString(second)).IsEqualTo("[other](/two)\n\n");
    }

    /// <summary>Both overloads handle code, malformed definitions, and terminal input without dropping source bytes.</summary>
    /// <param name="markdown">The source to rewrite.</param>
    /// <param name="expected">Expected reference-expanded Markdown.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("plain text", "plain text")]
    [Arguments("`[ref]: /fake`", "`[ref]: /fake`")]
    [Arguments("```md\n[ref]: /fake\n[ref]\n```\n[ref]: /real\n[ref] `[ref]`", "```md\n[ref]: /fake\n[ref]\n```\n[ref](/real) `[ref]`")]
    [Arguments("[ref]: /real\n[missing", "[missing")]
    [Arguments("[ref]: /real\n[text][missing", "[text][missing")]
    [Arguments("[ref]: /real\n[text][ ]", "[text][ ]")]
    [Arguments("[ref]: /real\n[]: /empty\n[]", "[]: /empty\n[]")]
    [Arguments("[ref]: /real\n[truncated]:\n", "[truncated]:\n")]
    [Arguments("[ref]: /real\n[blank]:\n\n[end]", "[blank]:\n\n[end]")]
    [Arguments("[ref]: /real\n[bad]: <unfinished\n[ref]", "[bad]: <unfinished\n[ref](/real)")]
    [Arguments("[ref]: /real\n[bad]: <unfinished\r\n[ref]", "[bad]: <unfinished\r\n[ref](/real)")]
    [Arguments("[ref]: /real\n[bad]: <<bad>\n[ref]", "[bad]: <<bad>\n[ref](/real)")]
    [Arguments("[ref]: /real\n[bad]: <", "[bad]: <")]
    [Arguments("[ref]: /real\n[bad]: <ok>\"no separator\"\n[ref]", "[bad]: <ok>\"no separator\"\n[ref](/real)")]
    [Arguments("[ref]: /real\n[label]", "[label]")]
    [Arguments("   [ref]: /real\n[ref]\n    [fake]: /fake\n[ref] [fake]", "[ref](/real)\n    [fake]: /fake\n[ref](/real) [fake]")]
    [Arguments("[ref]: /real\n ", " ")]
    [Arguments("[a\\]b]: /real\n[a\\]b]\n[unfinished\\", "[a\\]b](/real)\n[unfinished\\")]
    public async Task Rewrite_HandlesDefinitionAndCodeBoundaries(string markdown, string expected)
    {
        var input = Encoding.UTF8.GetBytes(markdown);
        ArrayBufferWriter<byte> writer = new();
        LinkReferenceRewriter.Rewrite(input, writer);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(expected);
        await Assert.That(Encoding.UTF8.GetString(LinkReferenceRewriter.Rewrite(input))).IsEqualTo(expected);
    }
}
