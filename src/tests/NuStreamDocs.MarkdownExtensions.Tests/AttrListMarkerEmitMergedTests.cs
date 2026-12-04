// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Text;
using NuStreamDocs.MarkdownExtensions.AttrList.Bytes;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Direct unit tests for the byte-only <c>AttrListMarker.EmitMerged</c> hot path.</summary>
public class AttrListMarkerEmitMergedTests
{
    /// <summary>An attr-list providing only an id emits a leading <c>id="..."</c> attribute when none exists.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IdOnlyWhenNoExisting()
    {
        var merged = EmitMerged(string.Empty, "#intro");
        await Assert.That(merged).IsEqualTo(" id=\"intro\"");
    }

    /// <summary>An attr-list id replaces an existing id at its original position.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IdReplacesExisting()
    {
        var merged = EmitMerged(" id=\"old\" data-x=\"y\"", "#new");
        await Assert.That(merged).IsEqualTo(" id=\"new\" data-x=\"y\"");
    }

    /// <summary>An attr-list class is appended to an existing class attribute.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ClassAppendsToExisting()
    {
        var merged = EmitMerged(" class=\"a\"", ".b .c");
        await Assert.That(merged).IsEqualTo(" class=\"a b c\"");
    }

    /// <summary>An attr-list kv pair replaces an existing same-named attribute and escapes <c>&amp;</c> in the value.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task KeyValueReplacesAndEscapes()
    {
        var merged = EmitMerged(" data-x=\"old\"", "data-x=\"a&b\"");
        await Assert.That(merged).IsEqualTo(" data-x=\"a&amp;b\"");
    }

    /// <summary>Bare flag-style attributes (<c>{: download }</c>) emit as bare attributes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BareKeyEmitsBareAttribute()
    {
        var merged = EmitMerged(" href=\"/x\"", "download");
        await Assert.That(merged).IsEqualTo(" href=\"/x\" download");
    }

    /// <summary>Multiple class tokens append in declaration order.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MultipleClassTokensInOrder()
    {
        var merged = EmitMerged(string.Empty, ".one .two .three");
        await Assert.That(merged).IsEqualTo(" class=\"one two three\"");
    }

    /// <summary>Existing attributes without overrides flow through untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PassesThroughUnaffectedAttributes()
    {
        var merged = EmitMerged(" data-a=\"1\" data-b=\"2\"", "#x");
        await Assert.That(merged).IsEqualTo(" data-a=\"1\" data-b=\"2\" id=\"x\"");
    }

    /// <summary>Incomplete values and unsupported name starts do not consume subsequent valid attributes.</summary>
    /// <param name="existing">Existing opening-tag attributes.</param>
    /// <param name="body">Attr-list body.</param>
    /// <param name="expected">The merged attribute list.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("   ", "#only", " id=\"only\"")]
    [Arguments(" % a=plain b=", ".x", " a=\"plain\" b class=\"x\"")]
    [Arguments(" _ns:tag-1.x=\"\"", "#x", " _ns:tag-1.x=\"\" id=\"x\"")]
    [Arguments(" :custom=\"t\"", "#x", " :custom=\"t\" id=\"x\"")]
    [Arguments("", "title=", " title")]
    [Arguments("", "title=\"unclosed", " title=\"unclosed\"")]
    [Arguments("", ". =invalid", "")]
    [Arguments("", "download\trole=button", " download role=\"button\"")]
    public async Task EmitMerged_AttributeTokenBoundaries_PreserveOtherAttributes(string existing, string body, string expected) =>
        await Assert.That(EmitMerged(existing, body)).IsEqualTo(expected);

    /// <summary>Caps apply independently to class and key tokens, preserving the first entries in source order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitMerged_MoreThanCap_PreservesEarlierClassAndKeyTokens()
    {
        const int MaximumTokens = 16;
        StringBuilder source = new();
        for (var i = 0; i <= MaximumTokens; i++)
        {
            _ = source.Append(CultureInfo.InvariantCulture, $".c{i} data-k{i}=v{i} ");
        }

        var output = EmitMerged(string.Empty, source.ToString());
        await Assert.That(output).StartsWith(" class=\"c0 c1");
        await Assert.That(output).Contains("c15\"");
        await Assert.That(output).EndsWith("data-k15=\"v15\"");
        await Assert.That(output).DoesNotContain("c16");
        await Assert.That(output).DoesNotContain("data-k16");
    }

    /// <summary>Truncated and non-attribute braces do not match the token grammar.</summary>
    /// <param name="source">Markup with malformed braces.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("{")]
    [Arguments("{  business")]
    [Arguments("{ 7 }")]
    [Arguments("{%plain}")]
    [Arguments("{  ")]
    [Arguments("no brace")]
    public async Task TryMatchMarker_MalformedBrace_DoesNotRecognizeAttributeList(string source) =>
        await Assert.That(AttrListMarker.TryMatchMarker(Encoding.UTF8.GetBytes(source), 0, out _, out _, out _)).IsFalse();

    /// <summary>A dangling brace does not count as a potential attribute-list opener.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IndexOfOpener_TruncatedBrace_DoesNotMatch() =>
        await Assert.That(AttrListMarker.IndexOfOpener("literal {"u8)).IsEqualTo(-1);

    /// <summary>Runs <c>EmitMerged</c> over a synthetic source span and returns the UTF-8 result as a string.</summary>
    /// <param name="existingAttrs">Existing attribute fragment (with leading space when non-empty).</param>
    /// <param name="attrListBody">Attr-list body contents (between the <c>{:</c> and <c>}</c> markers).</param>
    /// <returns>Merged attribute fragment as a string.</returns>
    /// <remarks>The synthetic span carries both the existing-attrs window and the attr-list body at known offsets, mirroring how the rewriter walks an opening tag.</remarks>
    private static string EmitMerged(string existingAttrs, string attrListBody)
    {
        var source = Encoding.UTF8.GetBytes($"{existingAttrs}{{:{attrListBody}}}");
        const int ExistingStart = 0;
        var existingEnd = existingAttrs.Length;
        var attrListStart = existingEnd + "{:".Length;
        var attrListEnd = source.Length - 1; // skip "}"

        ArrayBufferWriter<byte> sink = new();
        AttrListMarker.EmitMerged(source, ExistingStart, existingEnd, attrListStart, attrListEnd, sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
