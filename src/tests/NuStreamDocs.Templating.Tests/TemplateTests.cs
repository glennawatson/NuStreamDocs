// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Templating.Tests;

/// <summary>End-to-end tests for the UTF-8 Mustache-style <c>Template</c>.</summary>
public class TemplateTests
{
    /// <summary>Scalar key read from each navigation item.</summary>
    private const string TitleKey = "title";

    /// <summary>Section key used by tests with populated and nested item lists.</summary>
    private const string ItemsKey = "items";

    /// <summary>A literal-only template should round-trip its bytes verbatim.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RendersLiteralVerbatim()
    {
        var html = Render("hello world"u8, TemplateData.Empty);
        await Assert.That(html).IsEqualTo("hello world");
    }

    /// <summary>Escaped variable should HTML-escape its value.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EscapedVariableEscapesHtml()
    {
        var data = Build([("name", "a < b & c")], []);
        var html = Render("hi {{name}}"u8, data);
        await Assert.That(html).IsEqualTo("hi a &lt; b &amp; c");
    }

    /// <summary>Triple-mustache should write the value verbatim.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TripleVariableWritesRaw()
    {
        var data = Build([("html", "<i>x</i>")], []);
        var html = Render("{{{html}}}"u8, data);
        await Assert.That(html).IsEqualTo("<i>x</i>");
    }

    /// <summary>A truthy section should render its body once.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TruthySectionRendersBody()
    {
        var data = Build([("flag", "yes"), ("inner", "ok")], []);
        var html = Render("{{#flag}}[{{inner}}]{{/flag}}"u8, data);
        await Assert.That(html).IsEqualTo("[ok]");
    }

    /// <summary>A missing or empty scalar skips the body of a normal section.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FalsySectionSkipsBody()
    {
        var data = Build([("empty", string.Empty)], []);
        var html = Render("a{{#missing}}hidden{{/missing}}b{{#empty}}hidden{{/empty}}c"u8, data);
        await Assert.That(html).IsEqualTo("abc");
    }

    /// <summary>An inverted section should render only when the key is falsy.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvertedSectionRendersWhenFalsy()
    {
        var data = Build([("inner", "fallback")], []);
        var html = Render("{{^missing}}[{{inner}}]{{/missing}}"u8, data);
        await Assert.That(html).IsEqualTo("[fallback]");
    }

    /// <summary>Only empty scalars and empty lists render their inverted sections.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvertedSectionsDistinguishEmptyAndPopulatedValues()
    {
        var data = Build(
            [("filled", "yes"), ("empty", string.Empty)],
            [(ItemsKey, [TemplateData.Empty]), ("none", [])]);
        var html = Render(
            "{{^filled}}hidden{{/filled}}{{^empty}}one{{/empty}}{{^items}}hidden{{/items}}{{^none}}two{{/none}}"u8,
            data);
        await Assert.That(html).IsEqualTo("onetwo");
    }

    /// <summary>A section over an array of items should render the body once per item.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SectionIteratesEveryItem()
    {
        var first = Build([(TitleKey, "A")], []);
        var second = Build([(TitleKey, "B")], []);
        var third = Build([(TitleKey, "C")], []);
        var data = Build([], [("nav", [first, second, third])]);
        var html = Render("<{{#nav}}{{title}}|{{/nav}}>"u8, data);
        await Assert.That(html).IsEqualTo("<A|B|C|>");
    }

    /// <summary>Section iteration should expose the outer scope's scalars too.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SectionInheritsOuterScopeScalars()
    {
        var first = Build([(TitleKey, "A")], []);
        var second = Build([(TitleKey, "B")], []);
        var data = Build([("brand", "Site")], [("nav", [first, second])]);
        var html = Render("{{#nav}}[{{brand}}/{{title}}]{{/nav}}"u8, data);
        await Assert.That(html).IsEqualTo("[Site/A][Site/B]");
    }

    /// <summary>Partial inclusions should render the matching template under the current scope.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PartialIsIncludedAndRendered()
    {
        var partial = Template.Compile("{{name}}!"u8);
        Dictionary<string, Template> partials = [with(StringComparer.Ordinal)];
        partials["greeting"] = partial;
        var data = Build([("name", "world")], []);
        var html = RenderWithPartials("hi {{> greeting}}"u8, data, partials);
        await Assert.That(html).IsEqualTo("hi world!");
    }

    /// <summary>An unknown partial name should render as an empty span and not throw.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UnknownPartialRendersEmpty()
    {
        Dictionary<string, Template> partials = [with(StringComparer.Ordinal)];
        var html = RenderWithPartials("a{{> missing}}b"u8, TemplateData.Empty, partials);
        await Assert.That(html).IsEqualTo("ab");
    }

    /// <summary>A partial renders empty when the caller has no partial registry.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MissingPartialRegistryLeavesSurroundingText()
    {
        var html = Render("start{{> header}}end"u8, TemplateData.Empty);
        await Assert.That(html).IsEqualTo("startend");
    }

    /// <summary>Padding around a tag is trimmed, including a tag with no name.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PaddedTagNamesAreTrimmed()
    {
        var data = Build([("word", "visible")], []);
        var html = Render("a{{ \t }}b{{ \tword\t }}c"u8, data);
        await Assert.That(html).IsEqualTo("abvisiblec");
    }

    /// <summary>A dense template retains every substitution and its trailing literal.</summary>
    /// <param name="repetitions">Number of adjacent literal and variable pairs.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(8)]
    [Arguments(9)]
    [Arguments(65)]
    public async Task DenseTemplateKeepsAllInstructions(int repetitions)
    {
        var source = string.Concat(Enumerable.Repeat("x{{name}}", repetitions));
        var template = Template.Compile(Encoding.UTF8.GetBytes($"{source}!"));
        var data = Build([("name", "a")], []);
        ArrayBufferWriter<byte> writer = new();
        template.Render(data, writer);

        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan))
            .IsEqualTo($"{string.Concat(Enumerable.Repeat("xa", repetitions))}!");
    }

    /// <summary>Deep scalar sections can be compiled and rendered without a fixed nesting limit.</summary>
    /// <param name="depth">Number of nested sections.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(17)]
    [Arguments(65)]
    public async Task DeepScalarSectionsKeepMatchingOpenAndClose(int depth)
    {
        var opens = string.Concat(Enumerable.Repeat("{{#flag}}", depth));
        var closes = string.Concat(Enumerable.Repeat("{{/flag}}", depth));
        var data = Build([("flag", "yes")], []);
        var html = Render(Encoding.UTF8.GetBytes($"{opens}body{closes} after"), data);

        await Assert.That(html).IsEqualTo("body after");
    }

    /// <summary>Deep list scopes keep their parent iteration position after returning to the outer section.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DeepListSectionsKeepTheOuterIterationCursor()
    {
        const int Nesting = 17;
        var opens = string.Concat(Enumerable.Repeat("{{#items}}", Nesting));
        var closes = string.Concat(Enumerable.Repeat("{{/items}}", Nesting));
        var first = Build([(TitleKey, "first")], []);
        var second = Build([(TitleKey, "second")], []);
        for (var depth = 1; depth < Nesting; depth++)
        {
            first = Build([], [(ItemsKey, [first])]);
            second = Build([], [(ItemsKey, [second])]);
        }

        var data = Build([], [(ItemsKey, [first, second])]);
        var html = Render(Encoding.UTF8.GetBytes($"{opens}[{{{{title}}}}]{closes}"), data);

        await Assert.That(html).IsEqualTo("[first][second]");
    }

    /// <summary>Comments should be skipped at compile time.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CommentsAreSkipped()
    {
        var template = Template.Compile("a{{! ignore }}b"u8);
        ArrayBufferWriter<byte> writer = new();
        template.Render(TemplateData.Empty, writer);

        const int LiteralInstructions = 2;
        await Assert.That(template.InstructionCount).IsEqualTo(LiteralInstructions);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo("ab");
    }

    /// <summary>Malformed tags and sections report the exact UTF-8 byte offset.</summary>
    /// <param name="source">Malformed template text.</param>
    /// <param name="byteOffset">Expected position of the failure.</param>
    /// <param name="message">Expected error message.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("hi {{name", 3, "Unterminated tag.")]
    [Arguments("é{{", 2, "Unterminated tag.")]
    [Arguments("é{{/x}}", 2, "Section close without matching open.")]
    [Arguments("{{#x}}body", 10, "Unterminated section.")]
    [Arguments("{{#a}}body{{/b}}", 10, "Mismatched section close.")]
    public async Task MalformedSyntaxReportsByteOffset(string source, int byteOffset, string message)
    {
        var ex = Assert.Throws<TemplateSyntaxException>(() => Template.Compile(Encoding.UTF8.GetBytes(source)));
        await Assert.That(ex.ByteOffset).IsEqualTo(byteOffset);
        await Assert.That(ex.Message).IsEqualTo(message);
    }

    /// <summary>Convenience: compile + render with a partial map + decode.</summary>
    /// <param name="source">UTF-8 template source.</param>
    /// <param name="data">Root data scope.</param>
    /// <param name="partials">Compiled partial registry.</param>
    /// <returns>The rendered string.</returns>
    private static string RenderWithPartials(
        ReadOnlySpan<byte> source,
        TemplateData data,
        Dictionary<string, Template> partials)
    {
        var template = Template.Compile(source);
        ArrayBufferWriter<byte> writer = new();
        Dictionary<byte[], Template> bytePartials = [with(partials.Count, ByteArrayComparer.Instance)];
        foreach (var pair in partials)
        {
            bytePartials[Encoding.UTF8.GetBytes(pair.Key)] = pair.Value;
        }

        template.Render(data, bytePartials, writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }

    /// <summary>Convenience: compile + render + decode.</summary>
    /// <param name="source">UTF-8 template source.</param>
    /// <param name="data">Root data scope.</param>
    /// <returns>The rendered string.</returns>
    private static string Render(ReadOnlySpan<byte> source, TemplateData data)
    {
        var template = Template.Compile(source);
        ArrayBufferWriter<byte> writer = new();
        template.Render(data, writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }

    /// <summary>Convenience: builds a <c>TemplateData</c> from string literals.</summary>
    /// <param name="scalars">Scalar key/value pairs.</param>
    /// <param name="sections">Section key/value pairs.</param>
    /// <returns>The built data scope.</returns>
    private static TemplateData Build(
        (string Key, string Value)[] scalars,
        (string Key, TemplateData[] Items)[] sections)
    {
        Dictionary<byte[], ReadOnlyMemory<byte>> s = [with(scalars.Length, ByteArrayComparer.Instance)];
        for (var i = 0; i < scalars.Length; i++)
        {
            s[Encoding.UTF8.GetBytes(scalars[i].Key)] = Encoding.UTF8.GetBytes(scalars[i].Value);
        }

        Dictionary<byte[], TemplateData[]> t = [with(sections.Length, ByteArrayComparer.Instance)];
        for (var i = 0; i < sections.Length; i++)
        {
            t[Encoding.UTF8.GetBytes(sections[i].Key)] = sections[i].Items;
        }

        return new(s, t);
    }
}
