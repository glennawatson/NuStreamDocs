// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Macros.Tests;

/// <summary>Tests for <see cref="MacrosScanner"/> — variable substitution + code-region passthrough.</summary>
public class MacrosScannerTests
{
    /// <summary>Value used for the name variable.</summary>
    private const string WorldValue = "world";

    /// <summary>Capacity for a short rendered fixture.</summary>
    private const int InitialOutputCapacity = 64;

    /// <summary>Output space reserved for variable expansion.</summary>
    private const int OutputCapacityMultiplier = 2;

    /// <summary>Generated prose expands known names once without changing code or unresolved names.</summary>
    /// <param name="cancellationToken">Cancellation for generating macro contexts.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MacroExpansionMatchesTheMarkdownModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, 18], Gen.Int[0, 4], Gen.Int[3, 6], Gen.Bool, Gen.Bool)
            .Sample(
                (label, spacing, fenceWidth, tildeFence, escape) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var key = $"site.{label}-value";
                    var padding = new string(' ', spacing);
                    var marker = $"{{{{{padding}{key}{padding}}}}}";
                    var fence = new string(tildeFence ? '~' : '`', fenceWidth);
                    var literal = $"`{marker}` {{{{ missing-{label} }}}}\n{fence}\n{marker}\n{fence}\n";
                    var value = $"Café {label} < & > \" ' {{{{ next }}}}";
                    var expanded = escape ? $"Café {label} &lt; &amp; &gt; &quot; &#39; {{{{ next }}}}" : value;
                    var source = $"{marker} {literal}{marker}";
                    Dictionary<ApiCompatString, ApiCompatString> variables = new() { [key] = value, ["next"] = "unexpected" };
                    var actual = escape ? RewriteEscaped(source, variables) : Rewrite(source, variables);

                    return actual == $"{expanded} {literal}{expanded}";
                },
                seed: "0000007mYRGG",
                iter: 256,
                threads: 1);

    /// <summary>Simple <c>{{ name }}</c> resolves to the dictionary value.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SimpleVariableExpands()
    {
        var output = Rewrite("Hello {{ name }}!", new() { ["name"] = WorldValue });
        await Assert.That(output).IsEqualTo("Hello world!");
    }

    /// <summary>Whitespace inside the braces is optional.</summary>
    /// <param name="input">Input source.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("Hi {{name}}")]
    [Arguments("Hi {{ name }}")]
    [Arguments("Hi {{   name   }}")]
    public async Task WhitespaceVariantsAllResolve(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var output = Rewrite(input, new() { ["name"] = "x" });
        await Assert.That(output).IsEqualTo("Hi x");
    }

    /// <summary>An unknown name is left in place verbatim when no missing-callback is set.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownVariableLeftInPlace()
    {
        var output = Rewrite("Hello {{ unknown }}!", new() { ["other"] = "x" });
        await Assert.That(output).IsEqualTo("Hello {{ unknown }}!");
    }

    /// <summary>Fenced code blocks are not touched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FencedCodeIsSkipped()
    {
        const string Input = """
                             Hello {{ name }}.

                             ```python
                             print("{{ name }}")
                             ```

                             And {{ name }} again.
                             """;
        var output = Rewrite(Input, new() { ["name"] = "x" });
        await Assert.That(output).Contains("Hello x.");
        await Assert.That(output).Contains("print(\"{{ name }}\")");
        await Assert.That(output).Contains("And x again.");
    }

    /// <summary>Inline code spans (<c>`...`</c>) are skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineCodeIsSkipped()
    {
        var output = Rewrite("Use `{{ name }}` to interpolate {{ name }}.", new() { ["name"] = WorldValue });
        await Assert.That(output).IsEqualTo("Use `{{ name }}` to interpolate world.");
    }

    /// <summary>A multi-backtick code span is preserved, but an unmatched run is ordinary text.</summary>
    /// <param name="source">Text with a multi-backtick run.</param>
    /// <param name="expected">Text after expanding macros outside code.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("Literal ``a ` {{ name }}`` then {{ name }}", "Literal ``a ` {{ name }}`` then world")]
    [Arguments("Unmatched `` then {{ name }}", "Unmatched `` then world")]
    [Arguments("~~~\n{{ name }}\n~~~\n{{ name }}", "~~~\n{{ name }}\n~~~\nworld")]
    public async Task CodeDelimitersDecideWhetherMacrosExpand(string source, string expected)
    {
        var output = Rewrite(source, new() { ["name"] = WorldValue });
        await Assert.That(output).IsEqualTo(expected);
    }

    /// <summary>Truncated <c>{{</c> with no closing <c>}}</c> passes through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnterminatedMarkerPassesThrough()
    {
        var output = Rewrite("Hello {{ name", new() { ["name"] = "x" });
        await Assert.That(output).IsEqualTo("Hello {{ name");
    }

    /// <summary>A marker with only horizontal padding is copied both with and without closing braces.</summary>
    /// <param name="source">Markdown containing an empty marker.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("before {{ \t")]
    [Arguments("before {{ \t }} after")]
    public async Task EmptyMarkerPassesThrough(string source)
    {
        var output = Rewrite(source, new() { ["name"] = WorldValue });
        await Assert.That(output).IsEqualTo(source);
    }

    /// <summary>A mapped empty value removes the marker without consuming surrounding text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyVariableRemovesOnlyTheMarker()
    {
        var output = Rewrite("left{{ separator }}right", new() { ["separator"] = string.Empty });
        await Assert.That(output).IsEqualTo("leftright");
    }

    /// <summary>Names with non-identifier characters (spaces inside, dollar signs, etc.) are not substituted.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InvalidNameLeftInPlace()
    {
        var output = Rewrite("{{ has space }}", new() { ["has space"] = "x" });
        await Assert.That(output).IsEqualTo("{{ has space }}");
    }

    /// <summary>Dotted, hyphenated, and underscored names are valid.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DottedAndHyphenatedNamesResolve()
    {
        Dictionary<ApiCompatString, ApiCompatString> vars = new() { ["site.name"] = "S", ["my-var"] = "H", ["snake_case"] = "K" };
        var output = Rewrite("{{ site.name }} / {{ my-var }} / {{ snake_case }}", vars);
        await Assert.That(output).IsEqualTo("S / H / K");
    }

    /// <summary>EscapeHtml on emits HTML-escaped values.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EscapeHtmlEscapesEntities()
    {
        var output = RewriteEscaped("Value: {{ x }}", new() { ["x"] = "<a&b>\"' tail" });
        await Assert.That(output).IsEqualTo("Value: &lt;a&amp;b&gt;&quot;&#39; tail");
    }

    /// <summary>Multiple substitutions in one pass.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MultipleSubstitutionsInOnePass()
    {
        var output = Rewrite("{{ a }} - {{ b }} - {{ a }}", new() { ["a"] = "X", ["b"] = "Y" });
        await Assert.That(output).IsEqualTo("X - Y - X");
    }

    /// <summary>Plugin entry point with no variables registers and is a no-op.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PluginNoVariablesIsNoOp()
    {
        ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
        var input = "Hello {{ name }}."u8;
        PagePreRenderContext ctx = new("p.md", input, sink);
        new MacrosPlugin().PreRender(in ctx);
        await Assert.That(sink.WrittenSpan.SequenceEqual(input)).IsTrue();
    }

    /// <summary>WarnOnMissing fires the missing callback (verified via the public delegate path).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingCallbackFires()
    {
        List<string> missing = [];
        ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
        MacrosScanner.Rewrite(
            "Hi {{ name }}, {{ other }}"u8,
            static (n, out v) =>
            {
                if (n.SequenceEqual("name"u8))
                {
                    v = [.. "world"u8];
                    return true;
                }

                v = [];
                return false;
            },
            false,
            name => missing.Add(Encoding.UTF8.GetString(name)),
            sink);

        await Assert.That(missing.Count).IsEqualTo(1);
        await Assert.That(missing[0]).IsEqualTo("other");
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("Hi world, {{ other }}");
    }

    /// <summary>Helper that runs the plugin and returns the result string.</summary>
    /// <param name="input">Markdown source.</param>
    /// <param name="variables">Variables dictionary.</param>
    /// <returns>Rewritten markdown.</returns>
    private static string Rewrite(string input, Dictionary<ApiCompatString, ApiCompatString> variables)
    {
        MacrosPlugin plugin = new(MacrosOptions.Default.WithVariables(variables));
        ArrayBufferWriter<byte> sink = new(input.Length * OutputCapacityMultiplier);
        PagePreRenderContext ctx = new("p.md", Encoding.UTF8.GetBytes(input), sink);
        plugin.PreRender(in ctx);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }

    /// <summary>Helper that runs the plugin with HTML escaping and returns the result string.</summary>
    /// <param name="input">Markdown source.</param>
    /// <param name="variables">Variables dictionary.</param>
    /// <returns>Rewritten markdown.</returns>
    private static string RewriteEscaped(string input, Dictionary<ApiCompatString, ApiCompatString> variables)
    {
        MacrosPlugin plugin = new(MacrosOptions.Default.WithVariables(variables) with { EscapeHtml = true });
        ArrayBufferWriter<byte> sink = new(input.Length * OutputCapacityMultiplier);
        PagePreRenderContext ctx = new("p.md", Encoding.UTF8.GetBytes(input), sink);
        plugin.PreRender(in ctx);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
