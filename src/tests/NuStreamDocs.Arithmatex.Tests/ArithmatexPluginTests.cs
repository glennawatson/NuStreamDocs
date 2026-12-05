// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Security;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Arithmatex.Tests;

/// <summary>Lifecycle / registration tests for <c>ArithmatexPlugin</c>.</summary>
public class ArithmatexPluginTests
{
    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 64;

    /// <summary>Maximum generated formula identifier length.</summary>
    private const int MaxWordLength = 18;

    /// <summary>Both math wrappers deliver the original TeX as HTML text, while code is copied literally.</summary>
    /// <param name="cancellationToken">Cancellation for generated formulas.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PreRender_GeneratedMath_PreservesTexTextAndCode(CancellationToken cancellationToken)
    {
        const int Samples = 96;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        var operators = Gen.OneOf(" + ", "<", ">", " & ", @"\&");
        await Gen.Select(labels, operators).SampleAsync(
            async (label, operation) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tex = $"{label}{operation}β";
                var inline = $"${tex}$";
                var block = $"$$\n{tex}\n$$";
                var escaped = SecurityElement.Escape(tex);
                var leading = $"`{inline}`\n\n```tex\n{block}\n```\n\n";
                var markdown = $"{leading}{inline}\n\n{block}";
                var rewritten = RenderMath(markdown);
                await Assert.That(rewritten).StartsWith(leading);
                var html = RenderMarkdown(rewritten);
                await Assert.That(html).Contains($"<span class=\"arithmatex\">\\({escaped}\\)</span>");
                await Assert.That(html).Contains($"<div class=\"arithmatex\">\\[\n{escaped}\n\\]</div>");
            },
            iter: Samples);
    }

    /// <summary>Literal dollar signs do not terminate otherwise valid mathematics.</summary>
    /// <param name="cancellationToken">Cancellation for generated escaped formulas.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PreRender_GeneratedDollarEscapes_KeepsLiteralDollarsInsideAndOutsideMath(CancellationToken cancellationToken)
    {
        const int Samples = 64;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        await Gen.Select(labels, Gen.Bool).SampleAsync(
            async (label, display) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var literal = $"Literal \\${label}\\$.";
                var tex = display ? $"\\text{{{label}\\$$more}}" : $"\\text{{{label}\\$more}}";
                var marker = display ? "$$" : "$";
                var wrapped = display
                    ? $"""<div class="arithmatex">\[{tex}\]</div>"""
                    : $"""<span class="arithmatex">\({tex}\)</span>""";
                var rewritten = RenderMath($"{literal}\n\n{marker}{tex}{marker}");
                await Assert.That(rewritten).StartsWith($"{literal}\n\n");
                await Assert.That(RenderMarkdown(rewritten)).Contains(wrapped);
            },
            iter: Samples);
    }

    /// <summary>PreRender wraps inline math.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderWrapsInlineMath()
    {
        ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
        PagePreRenderContext ctx = new("p.md", "solve $x+1$"u8, sink);
        var plugin = new ArithmatexPlugin();
        var needsRewrite = plugin.NeedsRewrite(ctx.Source);
        IPagePreRenderPlugin preRender = plugin;
        preRender.PreRender(in ctx);

        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(needsRewrite).IsTrue();
        await Assert.That(plugin.NeedsRewrite("plain text"u8)).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("arithmatex");
    }

    /// <summary>Rendered HTML preserves inline math delimiters and the original TeX punctuation.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RenderingPreservesInlineTex()
    {
        ArrayBufferWriter<byte> markdown = new(InitialOutputCapacity);
        PagePreRenderContext context = new("p.md", """Solve $x_{i} < x_{j} + \pi$."""u8, markdown);
        new ArithmatexPlugin().PreRender(in context);

        ArrayBufferWriter<byte> html = new(InitialOutputCapacity);
        MarkdownRenderer.Render(markdown.WrittenSpan, html);
        await Assert.That(Encoding.UTF8.GetString(html.WrittenSpan))
            .Contains("""<span class="arithmatex">\(x_{i} &lt; x_{j} + \pi\)</span>""");
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new ArithmatexPlugin().Name.SequenceEqual("arithmatex"u8)).IsTrue();

    /// <summary>UseArithmatex registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseArithmatexRegisters()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseArithmatex()).IsSameReferenceAs(builder);
    }

    /// <summary>Returns the Markdown emitted through the normal pre-render hook.</summary>
    /// <param name="source">Generated Markdown.</param>
    /// <returns>Rewritten Markdown.</returns>
    private static string RenderMath(string source)
    {
        var output = new ArrayBufferWriter<byte>();
        PagePreRenderContext context = new("guide.md", Encoding.UTF8.GetBytes(source), output);
        new ArithmatexPlugin().PreRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Renders the rewritten Markdown to HTML as the build pipeline does.</summary>
    /// <param name="source">Rewritten Markdown.</param>
    /// <returns>Rendered HTML.</returns>
    private static string RenderMarkdown(string source)
    {
        var output = new ArrayBufferWriter<byte>();
        MarkdownRenderer.Render(Encoding.UTF8.GetBytes(source), output);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
