// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Xml.Linq;
using NuStreamDocs.Building;
using NuStreamDocs.Highlight.Languages.CFamily;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Lifecycle / registration tests for <c>HighlightPlugin</c>.</summary>
public class HighlightPluginTests
{
    /// <summary>The CSharpLanguageClass test value.</summary>
    private const string CSharpLanguageClass = "class=\"language-csharp\"";

    /// <summary>The highlighted C# type keyword expected from the test code blocks.</summary>
    private const string HighlightedInt = "<span class=\"kt\">int</span>";

    /// <summary>Gets the FSharpLanguage test value.</summary>
    private static ReadOnlySpan<byte> FSharpLanguageBytes => "fsharp"u8;

    /// <summary>Gets the CSharpLanguage test value.</summary>
    private static ReadOnlySpan<byte> CSharpLanguageBytes => "csharp"u8;

    /// <summary>Gets the PowerShellLanguage test value.</summary>
    private static ReadOnlySpan<byte> PowerShellLanguageBytes => "powershell"u8;

    /// <summary>Gets a code block with distinctive C# language markers.</summary>
    private static ReadOnlySpan<byte> CSharpDetectionSample =>
        "<pre><code>using System;\nnamespace Demo { public class Foo { private int _x; } }</code></pre>"u8;

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new HighlightPlugin().Name.SequenceEqual("highlight"u8)).IsTrue();

    /// <summary>Default options has no extra lexers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultOptions() =>
        await Assert.That(HighlightOptions.Default.ExtraLexers.Length).IsEqualTo(0);

    /// <summary>The stylesheet head entry names the installed asset and the plugin uses normal priority.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task HeadExtraReferencesInstalledStylesheet()
    {
        HighlightPlugin plugin = new();
        ArrayBufferWriter<byte> output = new();
        plugin.WriteHeadExtra(output);
        var asset = plugin.StaticAssets[0];
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan))
            .IsEqualTo($"<link rel=\"stylesheet\" href=\"/{asset.Path.Value}\">\n");
        await Assert.That(plugin.PostRenderPriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>String-shaped custom lexer configuration is applied before rendering.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ConfiguredAliasHighlightsWithItsCustomLexer()
    {
        var options = HighlightOptions.CreateFromStringLexers(("Custom-Language", CSharpLexer.Instance));
        HighlightPlugin plugin = new(options);
        var html = RunPostRender(plugin, "<pre><code class=\"language-CUSTOM-LANGUAGE\">int value = 42;</code></pre>"u8);
        await Assert.That(Encoding.UTF8.GetString(html)).Contains(HighlightedInt);
        await Assert.That(static () => HighlightOptions.CreateFromStringLexers()).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Incomplete code blocks remain unchanged during post-render rewriting.</summary>
    /// <param name="html">Rendered markup truncated before the complete code block.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("<pre><code class=\"language-\">empty alias</code></pre>")]
    [Arguments("<pre><code class=\"language-csharp")]
    [Arguments("<pre><code class=\"language-csharp\" missing delimiter")]
    [Arguments("<pre><code class=\"language-csharp\">var x = 1;")]
    [Arguments("<pre><code class=\"language-csharp\">var x = 1;</code>")]
    [Arguments("<pre><code>int value = 42;")]
    public async Task PreservesIncompleteCodeBlocks(string html)
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with { AutoDetectLanguage = true });
        var output = RunPostRender(plugin, Encoding.UTF8.GetBytes(html));
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(html);
    }

    /// <summary>Detection abstains for empty, tied, or out-of-window language hints.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DetectionRequiresAnUnambiguousSignalInTheScanWindow()
    {
        const int PrefixBeyondDetectionWindow = 4_096;
        HighlightPlugin plugin = new(HighlightOptions.Default with
        {
            AutoDetectLanguage = true,
            DetectionLanguages = [[.. CSharpLanguageBytes], [.. PowerShellLanguageBytes]],
        });

        var afterWindow = new string('x', PrefixBeyondDetectionWindow);
        string[] unchanged =
        [
            "<pre><code></code></pre>",
            "<pre><code>using System; namespace Demo { }\nInstall-Package NuStreamDocs\nWrite-Host ready</code></pre>",
            $"<pre><code>{afterWindow} using System; namespace Demo {{ }}</code></pre>",
        ];
        foreach (var html in unchanged)
        {
            var bytes = RunPostRender(plugin, Encoding.UTF8.GetBytes(html));
            await Assert.That(Encoding.UTF8.GetString(bytes)).IsEqualTo(html);
        }
    }

    /// <summary>NeedsRewrite returns false when no <c>language-X</c> code block is present.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoOpWhenNoCodeBlock() =>
        await Assert.That(new HighlightPlugin().NeedsRewrite("<p>plain</p>"u8)).IsFalse();

    /// <summary>Auto-detection keeps the built-in alias but renders with its registered override.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task AutoDetectionUsesOverriddenLexerForBuiltInAlias()
    {
        await Assert.That(LexerRegistry.Default.TryGet("text"u8, out var textLexer)).IsTrue();
        var options = HighlightOptions.CreateFromStringLexers(("CSHARP", textLexer!)) with { AutoDetectLanguage = true };
        var html = Encoding.UTF8.GetString(RunPostRender(new(options), CSharpDetectionSample));
        await Assert.That(html).Contains(CSharpLanguageClass);
        await Assert.That(html).Contains("using System;");
        await Assert.That(html).DoesNotContain("<span");
    }

    /// <summary>The post-render hook opts in for labeled blocks and for unlabeled blocks only with detection.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RewriteProbeMatchesConfiguredFenceKinds()
    {
        HighlightPlugin detect = new(HighlightOptions.Default with { AutoDetectLanguage = true });
        HighlightPlugin explicitOnly = new();
        await Assert.That(explicitOnly.NeedsRewrite("<pre><code class=\"language-csharp\">class Example { }</code></pre>"u8)).IsTrue();
        await Assert.That(explicitOnly.NeedsRewrite("<pre><code>example</code></pre>"u8)).IsFalse();
        await Assert.That(detect.NeedsRewrite("<pre><code>example</code></pre>"u8)).IsTrue();
        await Assert.That(detect.NeedsRewrite("<p>plain</p>"u8)).IsFalse();
    }

    /// <summary>An absent, empty, or incomplete title does not emit a title bar.</summary>
    /// <param name="opening">HTML opening tags, including any fence attributes.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("<pre><code class=\"language-csharp\" data-info=\"title=&quot;&quot;\">")]
    [Arguments("<pre><code class=\"language-csharp\" data-info=\"title=unfinished>")]
    public async Task EmptyOrIncompleteTitlesAreNotEmitted(string opening)
    {
        var output = RunPostRender(new(), Encoding.UTF8.GetBytes($"{opening}int x;</code></pre>"));
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).DoesNotContain("class=\"filename\"");
        await Assert.That(rendered).Contains(HighlightedInt);
    }

    /// <summary>Disabling title bars keeps the wrapper and the highlighted code.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task TitleBarCanBeDisabledIndependently()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with { EmitTitleBar = false });
        var output = RunPostRender(plugin, "<pre><code class=\"language-csharp\" data-info=\"title=example.cs\">int x;</code></pre>"u8);
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).Contains("<div class=\"highlight\">");
        await Assert.That(rendered).DoesNotContain("class=\"filename\"");
        await Assert.That(rendered).Contains(HighlightedInt);
    }

    /// <summary>A scoped detector handles an earlier unlabeled block before a later labeled block.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RewritesMixedFenceKindsInOrder()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with
        {
            AutoDetectLanguage = true,
            DetectionLanguages = [[.. CSharpLanguageBytes]],
        });
        var output = RunPostRender(plugin, """
            <pre><code>using System; namespace Guide { }</code></pre>
            <pre><code class="language-text">literal example</code></pre>
            """u8);
        var rendered = Encoding.UTF8.GetString(output);
        var detected = rendered.IndexOf(CSharpLanguageClass, StringComparison.Ordinal);
        var labeled = rendered.IndexOf("class=\"language-text\"", StringComparison.Ordinal);
        await Assert.That(detected).IsGreaterThanOrEqualTo(0);
        await Assert.That(labeled).IsGreaterThan(detected);
    }

    /// <summary>PostRender rewrites a known language block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewritesKnownLanguageBlock()
    {
        var output = RunPostRender(new(), "<pre><code class=\"language-csharp\">int x = 1;</code></pre>"u8);
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("class=\"kt\"");
    }

    /// <summary>Literal entity spellings in code survive HTML decoding and highlighting.</summary>
    /// <param name="annotated">Whether line numbers select the line-wrapped emitter.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LiteralEntitySpellingsSurviveHighlighting(bool annotated)
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with { LineNumbers = annotated });
        var html = "<pre><code class=\"language-csharp\">var text = &quot;&amp;amp; &amp;example; &amp;#x41;&quot;;</code></pre>"u8;
        var output = RunPostRender(plugin, html);
        var highlighted = XElement.Parse(Encoding.UTF8.GetString(output), LoadOptions.PreserveWhitespace);
        await Assert.That(highlighted.Element("pre")!.Element("code")!.Value)
            .IsEqualTo("var text = \"&amp; &example; &#x41;\";");
    }

    /// <summary>Unknown-language bodies pass through verbatim (no token spans), but the wrapper still applies — matches the standard mkdocs-material output shape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownLanguageBodyUnchanged()
    {
        var output = RunPostRender(new(), "<pre><code class=\"language-zzz\">just text</code></pre>"u8);
        await Assert.That(Encoding.UTF8.GetString(output))
            .IsEqualTo("<div class=\"highlight\"><pre><code class=\"language-zzz\">just text</code></pre></div>");
    }

    /// <summary>With <c>WrapInHighlightDiv = false</c>, the output preserves the original shape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WrapDisabledPreservesOriginalShape()
    {
        var html = "<pre><code class=\"language-zzz\">just text</code></pre>"u8;
        HighlightPlugin plugin = new(HighlightOptions.Default with { WrapInHighlightDiv = false });
        var output = RunPostRender(plugin, html);
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(Encoding.UTF8.GetString(html));
    }

    /// <summary>A <c>title="..."</c> in the fence-info string renders a <c>&lt;span class="filename"&gt;</c> above the block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TitleAttributeRendersFilenameSpan()
    {
        var output = RunPostRender(
            new(),
            "<pre><code class=\"language-zzz\" data-info=\"title=&quot;example.py&quot;\">x</code></pre>"u8);
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("<span class=\"filename\">example.py</span>");
    }

    /// <summary>The copy button is opt-in via <see cref="HighlightOptions.CopyButton"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CopyButtonOptInEmitsButton()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with { CopyButton = true });
        var output = RunPostRender(plugin, "<pre><code class=\"language-zzz\">x</code></pre>"u8);
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("<button class=\"md-clipboard");
    }

    /// <summary>Auto-detected blocks emit the copy button too — both options on, button must accompany the rewritten <c>language-…</c> form.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CopyButtonEmitsForAutoDetectedBlocks()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with { AutoDetectLanguage = true, CopyButton = true });

        var output = RunPostRender(plugin, CSharpDetectionSample);
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).Contains(CSharpLanguageClass);
        await Assert.That(rendered).Contains("<button class=\"md-clipboard");
    }

    /// <summary>UseHighlight() registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseHighlightRegisters() =>
        await Assert.That(new DocBuilder().UseHighlight()).IsTypeOf<DocBuilder>();

    /// <summary>UseHighlight(options) registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseHighlightOptionsRegisters() =>
        await Assert.That(new DocBuilder().UseHighlight(HighlightOptions.Default)).IsTypeOf<DocBuilder>();

    /// <summary>With auto-detect off, an unlabeled <c>&lt;pre&gt;&lt;code&gt;</c> block passes through untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnlabeledBlocksUntouchedByDefault()
    {
        var html = "<pre><code>using System;\nnamespace Demo { public class Foo {} }</code></pre>"u8;
        var output = RunPostRender(new(), html);
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(Encoding.UTF8.GetString(html));
    }

    /// <summary>With auto-detect on, an unlabeled C# block is detected and routed through the C# lexer.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AutoDetectClassifiesObviousCSharp()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with { AutoDetectLanguage = true });
        var output = RunPostRender(plugin, CSharpDetectionSample);
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).Contains(CSharpLanguageClass);
        await Assert.That(rendered).Contains("class=\"kd\"");
    }

    /// <summary>An unlabeled block that doesn't strongly resemble any registered language is left as-is when auto-detect is on.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AutoDetectLeavesAmbiguousBlocksUntouched()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with { AutoDetectLanguage = true });
        var html = "<pre><code>this is just plain prose with no code keywords at all</code></pre>"u8;
        var output = RunPostRender(plugin, html);
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(Encoding.UTF8.GetString(html));
    }

    /// <summary>The <see cref="HighlightOptions.DetectionLanguages"/> allow-list scopes the detector to a caller-declared subset; languages outside the list never match.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DetectionLanguagesAllowListExcludesOthers()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with
        {
            AutoDetectLanguage = true,
            DetectionLanguages = [[.. PowerShellLanguageBytes]]
        });

        // Strong C# signal — but C# isn't on the allow-list, so the detector must skip it.
        var html = CSharpDetectionSample;
        var output = RunPostRender(plugin, html);
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(Encoding.UTF8.GetString(html));
    }

    /// <summary>The allow-list still permits the matching language to be detected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DetectionLanguagesAllowListLetsMatchingLanguageThrough()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with
        {
            AutoDetectLanguage = true,
            DetectionLanguages = [[.. PowerShellLanguageBytes]]
        });

        var html = "<pre><code>Install-Package ReactiveUI.WPF\nGet-Item .\\foo\nWrite-Host hello</code></pre>"u8;
        var output = RunPostRender(plugin, html);
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("class=\"language-powershell\"");
    }

    /// <summary>
    /// The rxui-style allow-list (csharp / xml / bash / powershell / fsharp / json) labels an indented C# class body —
    /// the shape used by <c>docs/getting-started/compelling-example.md</c>.
    /// </summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RxuiCompellingExampleCSharpClassBlockIsDetected()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with
        {
            AutoDetectLanguage = true,
            DetectionLanguages =
            [
                [.. CSharpLanguageBytes],
                [.. "xml"u8],
                [.. "bash"u8],
                [.. PowerShellLanguageBytes],
                [.. FSharpLanguageBytes],
                [.. "json"u8]
            ]
        });

        // Body extracted verbatim from the rendered compelling-example/index.html (HTML-escaped, as the renderer emits).
        var html = """
                            <pre><code>// AppViewModel is where we will describe the interaction of our application.
                            // We can describe the entire application in one class since it&#39;s very small now.
                            // Most ViewModels will derive off ReactiveObject, while most Model classes will
                            // most derive off INotifyPropertyChanged
                            public class AppViewModel : ReactiveObject
                            {
                                // In ReactiveUI, this is the syntax to declare a read-write property
                                // that will notify Observers, as well as WPF, that a property has
                                // changed. If we declared this as a normal property, we couldn&#39;t tell
                                // when it has changed!
                                private string _searchTerm;
                                public string SearchTerm
                                {
                                    get =&gt; _searchTerm;
                                    set =&gt; this.RaiseAndSetIfChanged(ref _searchTerm, value);
                                }
                            }</code></pre>
                            """u8;

        var output = RunPostRender(plugin, html);
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).Contains(CSharpLanguageClass);
    }

    /// <summary>The rxui allow-list labels a PowerShell <c>Install-Package</c> snippet — the shape used at the top of compelling-example.md.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RxuiCompellingExamplePowerShellInstallPackageIsDetected()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with
        {
            AutoDetectLanguage = true,
            DetectionLanguages =
            [
                [.. CSharpLanguageBytes],
                [.. "xml"u8],
                [.. "bash"u8],
                [.. PowerShellLanguageBytes],
                [.. FSharpLanguageBytes],
                [.. "json"u8]
            ]
        });

        // Two separate Install-Package blocks, the way the page emits them.
        var html = "<pre><code>Install-Package ReactiveUI.WPF\nInstall-Package NuGet.Protocol</code></pre>"u8;

        var output = RunPostRender(plugin, html);
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("class=\"language-powershell\"");
    }

    /// <summary>The rxui allow-list labels an indented XAML <c>&lt;reactiveui:ReactiveWindow&gt;</c> block as XML — the shape used in the View sections of compelling-example.md.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RxuiCompellingExampleXamlBlockIsDetectedAsXml()
    {
        HighlightPlugin plugin = new(HighlightOptions.Default with
        {
            AutoDetectLanguage = true,
            DetectionLanguages =
            [
                [.. CSharpLanguageBytes],
                [.. "xml"u8],
                [.. "bash"u8],
                [.. PowerShellLanguageBytes],
                [.. FSharpLanguageBytes],
                [.. "json"u8]
            ]
        });

        var html = """
                            <pre><code>&lt;reactiveui:ReactiveWindow
                                x:Class=&quot;ReactiveDemo.MainWindow&quot;
                                xmlns=&quot;http://schemas.microsoft.com/winfx/2006/xaml/presentation&quot;
                                xmlns:x=&quot;http://schemas.microsoft.com/winfx/2006/xaml&quot;
                                xmlns:reactiveui=&quot;http://reactiveui.net&quot;
                                Title=&quot;ReactiveDemo&quot;&gt;
                            &lt;/reactiveui:ReactiveWindow&gt;</code></pre>
                            """u8;

        var output = RunPostRender(plugin, html);
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("class=\"language-xml\"");
    }

    /// <summary>Drives one PostRender call against a fresh sink and returns the rewritten bytes.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Input HTML bytes.</param>
    /// <returns>Rewritten output bytes.</returns>
    private static byte[] RunPostRender(HighlightPlugin plugin, ReadOnlySpan<byte> html)
    {
        const int InitialOutputCapacity = 128;
        var output = new ArrayBufferWriter<byte>(InitialOutputCapacity);
        PagePostRenderContext ctx = new("p.md", default, html, output);
        plugin.PostRender(in ctx);
        return [.. output.WrittenSpan];
    }
}
