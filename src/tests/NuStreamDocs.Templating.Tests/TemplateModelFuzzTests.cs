// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Templating.Tests;

/// <summary>Checks template instructions against generated scalar, scope and partial models.</summary>
public class TemplateModelFuzzTests
{
    /// <summary>Reproducible seed for all properties.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of cases for each model.</summary>
    private const int Samples = 128;

    /// <summary>Maximum bytes of generated ASCII identifier text.</summary>
    private const int MaximumWordLength = 20;

    /// <summary>Maximum item count per scope.</summary>
    private const int MaximumItems = 6;

    /// <summary>Alphabet containing the escaped characters and multibyte text.</summary>
    private const string Alphabet = "abé界&<>\"'";

    /// <summary>Scalar name used across different levels of the data model.</summary>
    private const string LabelKey = "label";

    /// <summary>Gets identifiers that do not contain template syntax.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Escape, raw, and absent variables agree with independently assembled HTML.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void VariablesPreserveRawValuesAndEscapeHtml()
    {
        var characters = Gen.Int[0, Alphabet.Length - 1].Select(static i => Alphabet[i]);
        Gen.String[characters, 0, MaximumWordLength].Sample(VerifyVariables, seed: Seed, iter: Samples, threads: 1);
    }

    /// <summary>Nested sections preserve item order, distinguish empty lists, and shadow or recover parent scalars.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void NestedSectionsFollowTheirLocalScopes() =>
        Gen.Select(Words, Words, Words.Array[0, MaximumItems]).Sample(VerifySections, seed: Seed, iter: Samples, threads: 1);

    /// <summary>A chain of known partials preserves the current row and omits a missing partial.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PartialChainsRenderUnderTheCurrentRow() =>
        Words.Array[0, MaximumItems].Sample(VerifyPartials, seed: Seed, iter: Samples, threads: 1);

    /// <summary>The parser reports positions in UTF-8 bytes, not character indices.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MalformedTagsReportUtf8Offsets() =>
        Gen.Select(Words, Gen.Bool).Sample(VerifyMalformedTag, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Checks scalar substitution with a separate escaped representation.</summary>
    /// <param name="payload">Generated value.</param>
    /// <returns>True when HTML matches the model.</returns>
    private static bool VerifyVariables(string payload)
    {
        var escaped = payload.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
        var data = Data([("value", payload)], []);
        return Render("{{value}}|{{{value}}}|{{&value}}|{{! not emitted }}{{absent}}"u8, data, null)
            == $"{escaped}|{payload}|{payload}|";
    }

    /// <summary>Checks nested iteration independently of the template’s instruction stream.</summary>
    /// <param name="site">Scalar inherited from the root.</param>
    /// <param name="category">Scalar local to the first list scope.</param>
    /// <param name="items">Scalars local to the nested list.</param>
    /// <returns>True when the exact rendered output is correct.</returns>
    private static bool VerifySections(string site, string category, string[] items)
    {
        var leaves = Array.ConvertAll(items, static item => Data([(LabelKey, item)], []));
        var row = Data([(LabelKey, category)], [("inner", leaves)]);
        var root = Data([("site", site), (LabelKey, "root")], [("outer", [row])]);
        var body = new StringBuilder(items is [] ? "empty" : string.Empty);
        foreach (var item in items)
        {
            _ = body.Append($"[{site}:{item}]");
        }

        var expected = $"root|{category}:{body}:{category}|root";
        return Render("{{label}}|{{#outer}}{{label}}:{{#inner}}[{{site}}:{{label}}]{{/inner}}{{^inner}}empty{{/inner}}:{{label}}{{/outer}}|{{label}}"u8, root, null) == expected;
    }

    /// <summary>Checks row scope and missing-partial behavior for nested partials.</summary>
    /// <param name="items">Rows in output order.</param>
    /// <returns>True when the output equals the row model.</returns>
    private static bool VerifyPartials(string[] items)
    {
        var leaves = Array.ConvertAll(items, static item => Data([(LabelKey, item)], []));
        Dictionary<byte[], Template> partials = [with(ByteArrayComparer.Instance)];
        partials[[.. "row"u8]] = Template.Compile("[{{label}}{{> suffix}}]"u8);
        partials[[.. "suffix"u8]] = Template.Compile(":{{label}}{{> missing}}"u8);
        var expected = new StringBuilder();
        foreach (var item in items)
        {
            _ = expected.Append($"[{item}:{item}]");
        }

        return Render("{{#rows}}{{> row}}{{/rows}}"u8, Data([], [("rows", leaves)]), partials) == expected.ToString();
    }

    /// <summary>Checks both malformed variable delimiters and unmatched sections.</summary>
    /// <param name="word">Generated text after a multibyte prefix.</param>
    /// <param name="closeSection">Whether the malformed input is a section close.</param>
    /// <returns>True when the error reports the location of the opening braces.</returns>
    private static bool VerifyMalformedTag(string word, bool closeSection)
    {
        var prefix = $"Café界{word}";
        var invalid = closeSection ? "{{/missing}}" : "{{missing";
        var bytes = Encoding.UTF8.GetBytes(prefix + invalid);
        var exception = Assert.Throws<TemplateSyntaxException>(() => Template.Compile(bytes));
        return exception.ByteOffset == Encoding.UTF8.GetByteCount(prefix);
    }

    /// <summary>Constructs a scope with generated UTF-8 scalar values and child scopes.</summary>
    /// <param name="values">Scalars.</param>
    /// <param name="groups">Child lists.</param>
    /// <returns>Data for the renderer.</returns>
    private static TemplateData Data((string Key, string Value)[] values, (string Key, TemplateData[] Items)[] groups)
    {
        Dictionary<byte[], ReadOnlyMemory<byte>> scalars = [with(values.Length, ByteArrayComparer.Instance)];
        foreach (var (key, value) in values)
        {
            scalars[Encoding.UTF8.GetBytes(key)] = Encoding.UTF8.GetBytes(value);
        }

        Dictionary<byte[], TemplateData[]> sections = [with(groups.Length, ByteArrayComparer.Instance)];
        foreach (var (key, items) in groups)
        {
            sections[Encoding.UTF8.GetBytes(key)] = items;
        }

        return new(scalars, sections);
    }

    /// <summary>Compiles and renders a model template, then decodes the output.</summary>
    /// <param name="source">UTF-8 template.</param>
    /// <param name="data">Root data scope.</param>
    /// <param name="partials">Available partial templates.</param>
    /// <returns>Rendered HTML.</returns>
    private static string Render(ReadOnlySpan<byte> source, TemplateData data, Dictionary<byte[], Template>? partials)
    {
        ArrayBufferWriter<byte> output = new();
        var template = Template.Compile(source);
        if (partials is null)
        {
            template.Render(data, output);
        }
        else
        {
            template.Render(data, partials, output);
        }

        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
