// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Layouts.Tests;

/// <summary>End-to-end tests for <see cref="LayoutsPlugin"/> via the post-render hook.</summary>
public class LayoutsPluginTests
{
    /// <summary>Page template name.</summary>
    private const string PageTemplateName = "page.html";

    /// <summary>Frontmatter selecting the default test template.</summary>
    private const string PageTemplateSource = "---\ntemplate: page.html\n---\n";

    /// <summary>Include depth limit.</summary>
    private const int IncludeDepthLimit = 3;

    /// <summary>Base template name.</summary>
    private const string BaseTemplateName = "base.html";

    /// <summary>Page render count.</summary>
    private const int PageRenderCount = 5;

    /// <summary>Number of markers needed to grow past the first rented token buffer.</summary>
    private const int DenseTemplateCount = 80;

    /// <summary>Each configuration reads the current disk template and each page supplies its own content.</summary>
    /// <param name="cancellationToken">Cancels configuration and disk writes.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedTemplateEditsReplaceTheCachedEdition(CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const int MaximumEdits = 7;
        const int MaximumWord = 20;
        await Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWord].Array[2, MaximumEdits].SampleAsync(
            async edits =>
            {
                using var fixture = new LayoutFixture();
                var plugin = new LayoutsPlugin(LayoutsOptions.Default.WithTemplateDirectory(fixture.Root));
                for (var i = 0; i < edits.Length; i++)
                {
                    var edition = $"edition-{i}-{edits[i]}";
                    var template = $"{edition}:{{{{ page.content }}}}";
                    await File.WriteAllTextAsync(Path.Combine(fixture.Root, PageTemplateName), template, cancellationToken);
                    await plugin.ConfigureAsync(new(default, default, [], new()), cancellationToken);
                    var content = $"<p>{i}</p>";
                    var output = LayoutFixture.RunWith(plugin, PageTemplateSource, content);
                    await Assert.That(output).IsEqualTo($"{edition}:{content}");
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>A page without a <c>template:</c> frontmatter key passes the rendered HTML through unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoTemplate_PassesThrough()
    {
        using var fixture = new LayoutFixture();
        const string Source = "# Hello\n";
        const string Html = "<h1>Hello</h1>";
        var output = fixture.Run(Source, Html);
        await Assert.That(output).IsEqualTo(Html);
    }

    /// <summary>A page that names a missing layout file logs a warning and falls back to the rendered HTML.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingTemplate_FallsBackToHtml()
    {
        using var fixture = new LayoutFixture();
        const string Source = "---\ntemplate: nope.html\n---\n";
        const string Html = "<p>Body</p>";
        RecordingDiagnosticLogger logger = new();
        var plugin = new LayoutsPlugin(LayoutsOptions.Default.WithTemplateDirectory(fixture.Root), logger);
        var output = LayoutFixture.RunWith(plugin, Source, Html);
        await Assert.That(output).IsEqualTo(Html);
        await Assert.That(logger.Messages.Count).IsEqualTo(1);
        await Assert.That(logger.Messages[0]).Contains("nope.html");
    }

    /// <summary><c>{{ page.content }}</c> in the layout is replaced with the rendered HTML.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PageContent_Substituted()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "<main>{{ page.content }}</main>");
        const string Source = "---\ntemplate: page.html\n---\n";
        const string Html = "<h1>Body</h1>";
        var output = fixture.Run(Source, Html);
        await Assert.That(output).IsEqualTo("<main><h1>Body</h1></main>");
    }

    /// <summary><c>{{ page.title }}</c> reads from the <c>title:</c> frontmatter key.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PageTitle_Substituted()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "<title>{{ page.title }}</title>");
        const string Source = "---\ntemplate: page.html\ntitle: Hello\n---\n";
        var output = fixture.Run(Source, string.Empty);
        await Assert.That(output).IsEqualTo("<title>Hello</title>");
    }

    /// <summary>Arbitrary frontmatter scalar keys are exposed under <c>page.X</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterScalar_Substituted()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "<sub>{{ page.subtitle }}</sub>");
        const string Source = "---\ntemplate: page.html\nsubtitle: hello world\n---\n";
        var output = fixture.Run(Source, string.Empty);
        await Assert.That(output).IsEqualTo("<sub>hello world</sub>");
    }

    /// <summary><c>{% include %}</c> splices another file at that point.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Include_Splices()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate("header.html", "<header>Site</header>");
        fixture.WriteTemplate(PageTemplateName, "{% include\t\"header.html\" %}<main>{{ page.content }}</main>");
        const string Source = "---\ntemplate: page.html\n---\n";
        const string Html = "<p>x</p>";
        var output = fixture.Run(Source, Html);
        await Assert.That(output).IsEqualTo("<header>Site</header><main><p>x</p></main>");
    }

    /// <summary>Recursive <c>{% include %}</c> stops at the configured depth cap.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IncludeDepth_Capped()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate("loop.html", "L{% include \"loop.html\" %}");
        fixture.WriteTemplate(PageTemplateName, "{% include \"loop.html\" %}");
        const string Source = "---\ntemplate: page.html\n---\n";
        var output = fixture.Run(Source, string.Empty, static opts => opts.WithMaxIncludeDepth(IncludeDepthLimit));

        // Initial include + 2 nested expansions before the cap kicks in.
        await Assert.That(output).IsEqualTo("LLL");
    }

    /// <summary><c>{% extends %}</c> + <c>{% block %}</c> overrides the parent block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExtendsBlock_Overrides()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(BaseTemplateName, "<html><body>{% block body %}DEFAULT{% endblock %}</body></html>");
        fixture.WriteTemplate(PageTemplateName, "{% extends \"base.html\" %}{% block body %}CHILD{% endblock %}");
        const string Source = "---\ntemplate: page.html\n---\n";
        var output = fixture.Run(Source, string.Empty);
        await Assert.That(output).IsEqualTo("<html><body>CHILD</body></html>");
    }

    /// <summary>Unmatched parent blocks render their own default content.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExtendsBlock_UnmatchedRendersParentDefault()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(BaseTemplateName, "[{% block a %}A{% endblock %}|{% block b %}B{% endblock %}]");
        fixture.WriteTemplate(PageTemplateName, "{% extends \"base.html\" %}{% block a %}AA{% endblock %}");
        const string Source = "---\ntemplate: page.html\n---\n";
        var output = fixture.Run(Source, string.Empty);
        await Assert.That(output).IsEqualTo("[AA|B]");
    }

    /// <summary><c>{{ super() }}</c> inside a child block emits the parent block's default content.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Super_EmitsParentContent()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(BaseTemplateName, "{% block body %}PARENT{% endblock %}");
        fixture.WriteTemplate(PageTemplateName, "{% extends \"base.html\" %}{% block body %}[{{ super() }}]{% endblock %}");
        const string Source = "---\ntemplate: page.html\n---\n";
        var output = fixture.Run(Source, string.Empty);
        await Assert.That(output).IsEqualTo("[PARENT]");
    }

    /// <summary>Unsupported tags log a warning and pass through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnsupportedTag_PassesThrough()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "[{% if x %}A{% endif %}]");
        const string Source = "---\ntemplate: page.html\n---\n";
        var output = fixture.Run(Source, string.Empty);
        await Assert.That(output).IsEqualTo("[{% if x %}A{% endif %}]");
    }

    /// <summary>Within a single build, the same template parses once even when many pages reference it.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Cache_SameBuild_TemplateParsedOnce()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "<main>{{ page.content }}</main>");
        const string Source = "---\ntemplate: page.html\n---\n";
        var opts = LayoutsOptions.Default.WithTemplateDirectory(fixture.Root);
        LayoutsPlugin plugin = new(opts);

        for (var i = 0; i < PageRenderCount; i++)
        {
            _ = LayoutFixture.RunWith(plugin, Source, $"<p>{i}</p>");
        }

        // 5 renders, one cached template entry.
        await Assert.That(LayoutFixture.GetCacheCount(plugin)).IsEqualTo(1);
    }

    /// <summary>Across builds (simulating serve-mode rebuilds) <see cref="LayoutsPlugin.ConfigureAsync"/> drops the cache so on-disk template edits take effect.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Cache_RebuildAfterConfigure_PicksUpDiskChanges()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "<main>FIRST {{ page.content }}</main>");
        const string Source = "---\ntemplate: page.html\n---\n";
        var opts = LayoutsOptions.Default.WithTemplateDirectory(fixture.Root);
        LayoutsPlugin plugin = new(opts);

        // First build.
        BuildConfigureContext ctx = new(default, default, [], new());
        await plugin.ConfigureAsync(ctx, CancellationToken.None);
        var firstOutput = LayoutFixture.RunWith(plugin, Source, "<p>x</p>");
        await Assert.That(firstOutput).IsEqualTo("<main>FIRST <p>x</p></main>");

        // Edit the template on disk (simulating a serve-mode file change).
        fixture.WriteTemplate(PageTemplateName, "<main>SECOND {{ page.content }}</main>");

        // Second build: ConfigureAsync clears the cache so the new bytes are picked up.
        await plugin.ConfigureAsync(ctx, CancellationToken.None);
        var secondOutput = LayoutFixture.RunWith(plugin, Source, "<p>y</p>");
        await Assert.That(secondOutput).IsEqualTo("<main>SECOND <p>y</p></main>");
    }

    /// <summary>Regression guard for the priority ordering — Layouts must run before any theme-shell plugin at <c>Latest, 0</c>.</summary>
    /// <returns>Async test.</returns>
    /// <remarks>
    /// An earlier version put Layouts at tiebreak <c>10</c>, which made it run after the theme and
    /// overwrite the full themed page with raw layout content (no chrome, no nav, no header).
    /// </remarks>
    [Test]
    public async Task PostRenderPriority_RunsBeforeThemeShell()
    {
        var layouts = new LayoutsPlugin().PostRenderPriority;
        PluginPriority themeShell = new(PluginBand.Latest);
        await Assert.That(layouts.Band).IsEqualTo(PluginBand.Latest);
        await Assert.That(layouts < themeShell).IsTrue();
        await Assert.That(layouts.Tiebreak < 0).IsTrue();
    }

    /// <summary>The plugin consults frontmatter even when the rendered body is empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyPageWithoutTemplate_WritesNothing()
    {
        var plugin = new LayoutsPlugin();
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new(default, [], [], output);
        plugin.PostRender(context);

        await Assert.That(plugin.Name.SequenceEqual("layouts"u8)).IsTrue();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.NeedsRewrite([])).IsTrue();
        await Assert.That(output.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Built-in path variables use an empty value when the page has no path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativePathAbsent_RendersEmptyUrl()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "[{{ page.url }}]");
        var plugin = new LayoutsPlugin(LayoutsOptions.Default.WithTemplateDirectory(fixture.Root));
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new(default, "---\ntemplate: 'page.html'\n---\n"u8, [], output);
        plugin.PostRender(context);

        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo("[]");
    }

    /// <summary>The last nonempty top-level title takes precedence over the scalar fallback.</summary>
    /// <param name="titleLines">Frontmatter title lines.</param>
    /// <param name="expected">Expected rendered title.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("title: 'First'\ntitle: \"Second\"", "Second")]
    [Arguments("  title: 'Indented'", "Indented")]
    [Arguments("title: ''\n  title: 'Ignored'", "")]
    public async Task TitlePrecedence_PreservesFallback(string titleLines, string expected)
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "{{ page.title }}");

        var rendered = fixture.Run($"---\ntemplate: page.html\n{titleLines}\n---\n", string.Empty);

        await Assert.That(rendered).IsEqualTo(expected);
    }

    /// <summary>Custom scalar variables recognize ASCII identifier punctuation and allow built-in overrides.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Frontmatter_BuiltInOverridesAndIdentifierPunctuation()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "<a href='{{ page.url }}' data-label='{{ page.Header.v2-x_name }}'>{{ page.content }}</a>{{ page.unknown }}");
        const string source = "---\ntemplate: page.html\nurl: /override/\ncontent: alternate\nHeader.v2-x_name: title\nskip key: invalid\n---\n";

        var result = fixture.Run(source, "body");

        await Assert.That(result).IsEqualTo("<a href='/override/' data-label='title'>alternate</a>");
    }

    /// <summary>Unsupported or unfinished template syntax remains literal.</summary>
    /// <param name="template">Template source with malformed syntax.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("{{ page.title")]
    [Arguments("{% include 'header.html'")]
    [Arguments("{{    }}{%   %}")]
    [Arguments("{{ page. }}|{{ page.bad key }}|{{ title }}{")]
    [Arguments("{% include %}|{% includes 'header.html' %}|{% block bad key %}")]
    [Arguments("{% include x %}|{% include '' %}|{% include 'different\" %}|{% include \"different' %}")]
    public async Task MalformedSyntax_PassesThrough(string template)
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, template);

        var output = fixture.Run(PageTemplateSource, string.Empty);

        await Assert.That(output).IsEqualTo(template);
    }

    /// <summary>A missing parent keeps the child's body and missing includes expand to nothing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingParentAndInclude_RenderChildDirectly()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, " \n{% extends 'missing-base' %}{% block body %}body{% include 'missing-header' %}{{ super() }}{% endblock %}");

        var output = fixture.Run(PageTemplateSource, string.Empty);

        await Assert.That(output).IsEqualTo(" \nbody");
    }

    /// <summary>A block without a matching end tag extends to the end of the document.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnterminatedOuterBlock_RendersThroughEnd()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "{% block a %}A{% block b %}{{ page.title }}{{ super() }}{% if x %}{% extends 'ignored' %}{{ bad{% endblock %}C");

        var output = fixture.Run("---\ntemplate: page.html\ntitle: B\n---\n", string.Empty);

        await Assert.That(output).IsEqualTo("AB{% if x %}{{ badC");
    }

    /// <summary>A closing block without an opening tag does not interrupt surrounding text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StrayClosingBlock_IsIgnored()
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "before{% endblock %}after");

        var output = fixture.Run(PageTemplateSource, string.Empty);

        await Assert.That(output).IsEqualTo("beforeafter");
    }

    /// <summary>A parsed template owns every token even after the temporary buffer is reused.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DenseTemplate_RendersEveryTokenOnCacheHit()
    {
        using var fixture = new LayoutFixture();
        var placeholders = new string('?', DenseTemplateCount);
        fixture.WriteTemplate(PageTemplateName, placeholders.Replace("?", "[{{ page.title }}]", StringComparison.Ordinal));
        fixture.WriteTemplate(BaseTemplateName, placeholders.Replace("?", "({{ page.title }})", StringComparison.Ordinal));
        var plugin = new LayoutsPlugin(LayoutsOptions.Default.WithTemplateDirectory(fixture.Root));

        var first = LayoutFixture.RunWith(plugin, "---\ntemplate: page.html\ntitle: first\n---\n", string.Empty);
        var other = LayoutFixture.RunWith(plugin, "---\ntemplate: base.html\ntitle: other\n---\n", string.Empty);
        var second = LayoutFixture.RunWith(plugin, "---\ntemplate: page.html\ntitle: second\n---\n", string.Empty);

        await Assert.That(first).IsEqualTo(placeholders.Replace("?", "[first]", StringComparison.Ordinal));
        await Assert.That(other).IsEqualTo(placeholders.Replace("?", "(other)", StringComparison.Ordinal));
        await Assert.That(second).IsEqualTo(placeholders.Replace("?", "[second]", StringComparison.Ordinal));
    }

    /// <summary>An empty or whitespace-only template does not fall back to the page body.</summary>
    /// <param name="template">Template containing no variables or tags.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(" \n \t")]
    public async Task EmptyOrWhitespaceTemplate_IsAValidLayout(string template)
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, template);

        var output = fixture.Run(PageTemplateSource, "fallback");

        await Assert.That(output).IsEqualTo(template);
    }

    /// <summary>Both name forms resolve to the template with and without the cache.</summary>
    /// <param name="name">Template name with or without an extension.</param>
    /// <param name="useCache">Whether to retain the parsed template.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("page", false)]
    [Arguments("page", true)]
    [Arguments(PageTemplateName, false)]
    public async Task TemplateName_ResolvesWithOrWithoutExtension(string name, bool useCache)
    {
        using var fixture = new LayoutFixture();
        fixture.WriteTemplate(PageTemplateName, "<b>{{ page.content }}</b>");
        var layout = LayoutContext.FromPage([], "body"u8, []);
        ArrayBufferWriter<byte> output = new();
        var rendered = LayoutRenderer.Render(Encoding.UTF8.GetBytes(name), fixture.Root, layout, IncludeDepthLimit, output, NullLogger.Instance, useCache ? new() : null);

        await Assert.That(rendered).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo("<b>body</b>");
    }

    /// <summary>Rendering returns false without a template name or directory.</summary>
    /// <param name="hasName">Whether a template name was supplied.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MissingNameOrDirectory_DoesNotRender(bool hasName)
    {
        using var fixture = new LayoutFixture();
        var layout = LayoutContext.FromPage([], "body"u8, []);
        ArrayBufferWriter<byte> output = new();
        var rendered = LayoutRenderer.Render(hasName ? "page"u8 : [], hasName ? default : fixture.Root, layout, IncludeDepthLimit, output, NullLogger.Instance, null);

        await Assert.That(rendered).IsFalse();
        await Assert.That(output.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Helper that wires up a temp template directory + plugin and exposes a one-shot run.</summary>
    private sealed class LayoutFixture : IDisposable
    {
        /// <summary>Initial capacity for rendered fixture HTML.</summary>
        private const int InitialOutputCapacity = 256;

        /// <summary>Root directory layouts are written to.</summary>
        private readonly string _root = Directory.CreateTempSubdirectory("layouts-tests").FullName;

        /// <summary>Gets the template root.</summary>
        public DirectoryPath Root => _root;

        /// <summary>Runs <paramref name="plugin"/> against a fresh page without re-creating the plugin (so the per-plugin cache survives between calls).</summary>
        /// <param name="plugin">Plugin instance.</param>
        /// <param name="source">UTF-8 markdown source.</param>
        /// <param name="html">Pre-rendered HTML body.</param>
        /// <returns>Rewritten HTML.</returns>
        public static string RunWith(LayoutsPlugin plugin, string source, string html)
        {
            ArgumentNullException.ThrowIfNull(plugin);
            ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
            PagePostRenderContext ctx = new(
                "p.md",
                Encoding.UTF8.GetBytes(source),
                Encoding.UTF8.GetBytes(html),
                sink);
            IPagePostRenderPlugin postRender = plugin;
            postRender.PostRender(in ctx);
            return Encoding.UTF8.GetString(sink.WrittenSpan);
        }

        /// <summary>Returns the current cache size for <paramref name="plugin"/>.</summary>
        /// <param name="plugin">Plugin instance.</param>
        /// <returns>Cached entry count.</returns>
        public static int GetCacheCount(LayoutsPlugin plugin)
        {
            ArgumentNullException.ThrowIfNull(plugin);
            return plugin.GetCacheForTests().Count;
        }

        /// <summary>Writes a template file to the temp root.</summary>
        /// <param name="name">File name (e.g. <c>page.html</c>).</param>
        /// <param name="content">Template body.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteTemplate(string name, string content) =>
            File.WriteAllBytes(Path.Combine(_root, name), Encoding.UTF8.GetBytes(content));

        /// <summary>Runs the plugin with default options.</summary>
        /// <param name="source">UTF-8 markdown source (frontmatter + body).</param>
        /// <param name="html">Pre-rendered HTML body.</param>
        /// <returns>Rewritten HTML.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string Run(string source, string html) =>
            Run(source, html, static opts => opts);

        /// <summary>Runs the plugin with caller-customized options.</summary>
        /// <param name="source">UTF-8 markdown source.</param>
        /// <param name="html">Pre-rendered HTML body.</param>
        /// <param name="configure">Options customization (the template directory is pre-set).</param>
        /// <returns>Rewritten HTML.</returns>
        public string Run(string source, string html, Func<LayoutsOptions, LayoutsOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            var opts = configure(LayoutsOptions.Default.WithTemplateDirectory(Root));
            LayoutsPlugin plugin = new(opts);
            ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
            PagePostRenderContext ctx = new(
                "p.md",
                Encoding.UTF8.GetBytes(source),
                Encoding.UTF8.GetBytes(html),
                sink);
            plugin.PostRender(in ctx);
            return Encoding.UTF8.GetString(sink.WrittenSpan);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (!Directory.Exists(_root))
            {
                return;
            }

            Directory.Delete(_root, true);
        }
    }
}
