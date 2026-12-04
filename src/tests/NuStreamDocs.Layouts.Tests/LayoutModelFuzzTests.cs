// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Layouts.Tests;

/// <summary>Checks layouts rendered through the plugin against generated page and include models.</summary>
public class LayoutModelFuzzTests
{
    /// <summary>Fixed seed for reproducible property runs.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Cases for each filesystem-backed model.</summary>
    private const int Samples = 48;

    /// <summary>Maximum generated text suffix length.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Largest include cap exercised by the cycle model.</summary>
    private const int MaximumDepth = 6;

    /// <summary>Frontmatter header selecting the test layout.</summary>
    private const string Frontmatter = "---\ntemplate: page\n";

    /// <summary>Filename of the selected test layout.</summary>
    private const string PageFile = "page.html";

    /// <summary>Gets inline metadata that cannot change the surrounding frontmatter syntax.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Cached templates render the current page’s variables and preserve the legacy title fallback.</summary>
    /// <param name="cancellationToken">Cancellation for fixture writes and generation.</param>
    /// <returns>The property test.</returns>
    [Test]
    public async Task CachedLayoutUsesCurrentPageValues(CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory("layout-model");
        try
        {
            await WriteAsync(root, PageFile, "<h1>{{ page.title }}</h1>{{ page.subtitle }}|{{ page.url }}|{{ page.content }}|{{ page.absent }}", cancellationToken);
            LayoutsPlugin plugin = new(LayoutsOptions.Default.WithTemplateDirectory(root.FullName));
            Gen.Select(Words, Words, Gen.Bool).Sample(
                (word, secondary, topLevel) => VerifyPageValues(plugin, word, secondary, topLevel, cancellationToken),
                seed: Seed,
                iter: Samples,
                threads: 1);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Block overrides, the parent default, and an included fragment see the same page.</summary>
    /// <param name="cancellationToken">Cancellation for fixture writes and generation.</param>
    /// <returns>The property test.</returns>
    [Test]
    public async Task IncludeAndSuperKeepTheirPlaceInTheOutput(CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory("layout-inherit-model");
        try
        {
            await WriteAsync(root, "base.html", "<main>{% block body %}<h2>{{ page.title }}</h2>{% endblock %}|{% block footer %}F{% endblock %}</main>", cancellationToken);
            await WriteAsync(root, "part.html", "<aside>{{ page.subtitle }}</aside>", cancellationToken);
            await WriteAsync(root, PageFile, """{% extends "base" %}{% block body %}{% include "part" %}{{ super() }}{{ page.content }}{% endblock %}""", cancellationToken);
            LayoutsPlugin plugin = new(LayoutsOptions.Default.WithTemplateDirectory(root.FullName));
            Gen.Select(Words, Words).Sample(
                (title, subtitle) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var source = $"{Frontmatter}title: {title}\nsubtitle: Café {subtitle}\n---\n";
                    var content = $"<p>{subtitle}</p>";
                    return Render(plugin, source, content, "guide.md")
                        == $"<main><aside>Café {subtitle}</aside><h2>{title}</h2>{content}|F</main>";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Generated include limits terminate recursive includes without omitting the caller’s trailing output.</summary>
    /// <param name="cancellationToken">Cancellation for fixture writes and generation.</param>
    /// <returns>The property test.</returns>
    [Test]
    public async Task IncludeCycleStopsAtTheConfiguredDepth(CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory("layout-depth-model");
        try
        {
            await WriteAsync(root, PageFile, """[{% include "loop" %}]{{ page.content }}""", cancellationToken);
            await WriteAsync(root, "loop.html", """x{% include "loop" %}""", cancellationToken);
            Gen.Select(Words, Gen.Int[1, MaximumDepth]).Sample(
                (payload, depth) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var options = LayoutsOptions.Default.WithTemplateDirectory(root.FullName).WithMaxIncludeDepth(depth);
                    return Render(new(options), $"{Frontmatter}---\n", payload, "guide.md")
                        == $"[{new string('x', depth)}]{payload}";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Checks mutable page inputs against one cached layout.</summary>
    /// <param name="plugin">Layouts plugin with a warmable cache.</param>
    /// <param name="word">Current title suffix.</param>
    /// <param name="secondary">Subtitle and body suffix.</param>
    /// <param name="topLevel">Whether a top-level title takes precedence over the indented title.</param>
    /// <param name="cancellationToken">Cancellation for the generated case.</param>
    /// <returns>True when the rendered HTML contains the current page’s values.</returns>
    private static bool VerifyPageValues(LayoutsPlugin plugin, string word, string secondary, bool topLevel, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var title = topLevel ? $"Primary {word}" : $"Legacy {word}";
        var fields = topLevel ? $"title: \"{title}\"\nchild:\n  title: Ignored\n" : $"child:\n  title: '{title}'\n";
        var body = $"<p>{secondary} &amp; page</p>";
        var page = $"docs/{word}.md";
        return Render(plugin, $"{Frontmatter}{fields}subtitle: Café {secondary}\n---\n", body, page)
            == $"<h1>{title}</h1>Café {secondary}|{page}|{body}|";
    }

    /// <summary>Invokes the public post-render hook.</summary>
    /// <param name="plugin">Layouts plugin.</param>
    /// <param name="source">Original Markdown and frontmatter.</param>
    /// <param name="html">Rendered body.</param>
    /// <param name="path">Current page path.</param>
    /// <returns>Rewritten HTML.</returns>
    private static string Render(LayoutsPlugin plugin, string source, string html, FilePath path)
    {
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new(path, Encoding.UTF8.GetBytes(source), Encoding.UTF8.GetBytes(html), output);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Writes a UTF-8 layout fixture.</summary>
    /// <param name="root">Temporary fixture directory.</param>
    /// <param name="name">Relative template filename.</param>
    /// <param name="source">Template source.</param>
    /// <param name="cancellationToken">Cancellation for file I/O.</param>
    /// <returns>The write task.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task WriteAsync(DirectoryInfo root, string name, string source, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(Path.Combine(root.FullName, name), source, cancellationToken);
}
