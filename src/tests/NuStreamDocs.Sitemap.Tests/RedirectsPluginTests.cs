// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Sitemap.Tests;

/// <summary>Behavior tests for <c>RedirectsPlugin</c> covering config file + frontmatter alias paths.</summary>
public class RedirectsPluginTests
{
    /// <summary>Source URL shared by the redirect fixtures.</summary>
    private const string AliasFileName = "old.html";

    /// <summary>Markdown source filename used by frontmatter fixtures.</summary>
    private const string PageFileName = "page.md";

    /// <summary>File name for the default YAML settings.</summary>
    private const string ConfigFileName = "redirects.yml";

    /// <summary>Nested path shared by the redirect fixtures.</summary>
    private const string GuideDirectory = "guide";

    /// <summary>Alias forms normalize to stable output paths while a configured redirect wins on conflict.</summary>
    /// <param name="cancellationToken">Cancellation for generated redirect inputs and output reads.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Finalize_GeneratedAliasAndConfig_ResolvesDestinationAndEscapesQueries(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaxLabelLength = 12;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength];
        await Gen.Select(labels, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (label, inline, directoryStyle, useConfig) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var input = new RedirectsTempDir();
                using var output = new RedirectsTempDir();
                var guide = Directory.CreateDirectory(Path.Combine(input.Root, GuideDirectory)).FullName;
                var legacy = $"legacy/{label}";
                var outputPath = directoryStyle ? $"{legacy}/index.html" : $"{legacy}.html";
                var alias = directoryStyle ? $"{legacy}/" : legacy;
                var aliases = inline ? $"[{alias}]" : $"\n  - '{alias}'";
                await File.WriteAllTextAsync(Path.Combine(guide, PageFileName), $"---\naliases: {aliases}\n---\n# Guide", cancellationToken);

                var expected = $"/{GuideDirectory}/page.html";
                if (useConfig)
                {
                    var destination = $"/replacement/{label}.html?one=1&two=2";
                    await File.WriteAllTextAsync(Path.Combine(input.Root, ConfigFileName), $"{outputPath}: '{destination}'\n", cancellationToken);
                    expected = $"/replacement/{label}.html?one=1&amp;two=2";
                }

                var plugin = new RedirectsPlugin();
                await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), cancellationToken);
                await plugin.FinalizeAsync(new(output.Root, []), cancellationToken);
                var rendered = await File.ReadAllTextAsync(Path.Combine(output.Root, outputPath), cancellationToken);
                await Assert.That(rendered).Contains($"<meta http-equiv=\"refresh\" content=\"0; url={expected}\">");
                await Assert.That(rendered).Contains($"<link rel=\"canonical\" href=\"{expected}\">");
            },
            iter: Samples);
    }

    /// <summary>A redirects.yml file is loaded and merged into the redirect map.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LoadsConfigFile()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        var configPath = Path.Combine(input.Root, ConfigFileName);
        const string ConfigBody = "old.html: /new.html\nlegacy/page.html: \"/guide/intro.html\"\n";
        await File.WriteAllTextAsync(configPath, ConfigBody);

        RedirectsPlugin plugin = new();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(output.Root, AliasFileName))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(output.Root, "legacy", "page.html"))).IsTrue();
    }

    /// <summary>Per-page <c>aliases:</c> frontmatter lists become redirect stubs targeting the page.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterAliasesEmitStubs()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        _ = Directory.CreateDirectory(Path.Combine(input.Root, GuideDirectory));
        await File.WriteAllTextAsync(
            Path.Combine(input.Root, GuideDirectory, "intro.md"),
            "---\naliases:\n  - old/page\n  - really/old\n---\nbody");

        RedirectsPlugin plugin = new();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        var aliasHtml = await File.ReadAllTextAsync(Path.Combine(output.Root, "old", "page.html"));
        await Assert.That(aliasHtml).Contains("guide/intro.html");
    }

    /// <summary>Inline list aliases (<c>[a, b]</c>) work too.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineListAliasesEmitStubs()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(
            Path.Combine(input.Root, PageFileName),
            "---\naliases: [\"old.html\", \"prev.html\"]\n---\nbody");

        RedirectsPlugin plugin = new();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(output.Root, AliasFileName))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(output.Root, "prev.html"))).IsTrue();
    }

    /// <summary>Aliases ending in <c>/</c> are normalized to <c>index.html</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TrailingSlashAliasNormalizesToIndex()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(Path.Combine(input.Root, PageFileName), "---\naliases:\n  - section/\n---\nbody");

        RedirectsPlugin plugin = new();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(output.Root, "section", "index.html"))).IsTrue();
    }

    /// <summary>Disabling alias scanning skips frontmatter aliases entirely.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ScanFrontmatterAliasesDisabled()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(Path.Combine(input.Root, PageFileName), "---\naliases:\n  - skipped.html\n---\nbody");

        var options = RedirectsOptions.Default with { ScanFrontmatterAliases = false, LoadConfigFile = false };
        RedirectsPlugin plugin = new(options, []);
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(output.Root, "skipped.html"))).IsFalse();
    }

    /// <summary>Static seed entries win over alias entries on conflict.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StaticEntriesWinOverAliases()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(Path.Combine(input.Root, "loses.md"), "---\naliases:\n  - old.html\n---\nbody");

        RedirectsPlugin plugin = new((AliasFileName, "/wins.html"));
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        var html = await File.ReadAllTextAsync(Path.Combine(output.Root, AliasFileName));
        await Assert.That(html).Contains("/wins.html");
    }

    /// <summary>Pages without frontmatter at all simply skip the alias scan.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoFrontmatterIsHarmless()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(Path.Combine(input.Root, PageFileName), "just body");

        RedirectsPlugin plugin = new();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        // No stubs written.
        await Assert.That(Directory.GetFiles(output.Root)).IsEmpty();
    }

    /// <summary>RedirectsPlugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new RedirectsPlugin().Name.SequenceEqual("redirects"u8)).IsTrue();

    /// <summary>Static seed entries with whitespace-only from/to are filtered out.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BlankSeedEntriesIgnored()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        RedirectsPlugin plugin = new(("good.html", "/dest.html"), (string.Empty, "/x"), ("from", "  "), ("   ", "   "));
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(output.Root, "good.html"))).IsTrue();
        await Assert.That(Directory.GetFiles(output.Root).Length).IsEqualTo(1);
    }

    /// <summary>An empty merged map skips writing anything.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyMergedMapWritesNothing()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        RedirectsPlugin plugin = new();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(Directory.GetFiles(output.Root)).IsEmpty();
    }

    /// <summary>LoadConfigFile=false bypasses the redirects.yml read even when the file exists.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LoadConfigFileDisabled()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(Path.Combine(input.Root, ConfigFileName), "old.html: /new.html\n");

        RedirectsPlugin plugin = new(RedirectsOptions.Default with { LoadConfigFile = false }, []);
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(output.Root, AliasFileName))).IsFalse();
    }

    /// <summary>An alias with no extension picks up <c>.html</c>; one already ending <c>.html</c> is left intact.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AliasExtensionNormalization()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(
            Path.Combine(input.Root, PageFileName),
            "---\naliases: [bare, already.html, with-ext.HTML]\n---\nbody");

        RedirectsPlugin plugin = new();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(output.Root, "bare.html"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(output.Root, "already.html"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(output.Root, "with-ext.HTML"))).IsTrue();
    }

    /// <summary>The redirect stub HTML-attribute-escapes each special char in the destination URL.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StubAttributeEscapesEverySpecialChar()
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        RedirectsPlugin plugin = new(("from.html", "/dst?a=1&b=\"2\"<3>"));
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(output.Root, []), CancellationToken.None);

        var stub = await File.ReadAllTextAsync(Path.Combine(output.Root, "from.html"));
        await Assert.That(stub).Contains("&amp;");
        await Assert.That(stub).Contains("&quot;");
        await Assert.That(stub).Contains("&lt;");
        await Assert.That(stub).Contains("&gt;");
    }

    /// <summary>Non-mapping lines and blank target URLs do not create redirect stubs.</summary>
    /// <param name="cancellationToken">Cancels fixture I/O and plugin execution.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_NonMappingRowsAndEmptyTargets_SkipsThoseRows(CancellationToken cancellationToken)
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        var config = Path.Combine(input.Root, ConfigFileName);
        await File.WriteAllTextAsync(config, "# redirects\n: bad\nempty.html: ''\nold.html: /destination.html\n", cancellationToken);

        var plugin = new RedirectsPlugin();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), cancellationToken);
        await plugin.FinalizeAsync(new(output.Root, []), cancellationToken);

        var expected = Path.Combine(output.Root, AliasFileName);
        var files = Directory.GetFiles(output.Root);
        await Assert.That(files.Length).IsEqualTo(1);
        await Assert.That(files).Contains(expected);
        await Assert.That(await File.ReadAllTextAsync(expected, cancellationToken)).Contains("/destination.html");
    }

    /// <summary>An empty or missing input directory gives discovery nothing to scan.</summary>
    /// <param name="emptyPath">Whether to omit the input path rather than name a missing directory.</param>
    /// <param name="cancellationToken">Cancels plugin execution.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task DiscoverAsync_UnavailableInput_SkipsDiscovery(bool emptyPath, CancellationToken cancellationToken)
    {
        using RedirectsTempDir output = new();
        var root = emptyPath ? string.Empty : Path.Combine(output.Root, "missing");
        var plugin = new RedirectsPlugin();
        await plugin.DiscoverAsync(new(root, output.Root, [], new()), cancellationToken);
        await plugin.FinalizeAsync(new(output.Root, []), cancellationToken);

        await Assert.That(Directory.GetFiles(output.Root)).IsEmpty();
    }

    /// <summary>Explicitly empty configuration and frontmatter names disable both optional sources.</summary>
    /// <param name="cancellationToken">Cancels fixture I/O and plugin execution.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_EmptySourceNames_SkipsBothSources(CancellationToken cancellationToken)
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(Path.Combine(input.Root, ConfigFileName), "configured.html: /destination.html", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(input.Root, PageFileName), "---\naliases: [other.html]\n---\nbody", cancellationToken);

        var options = RedirectsOptions.Default with { ConfigFileName = string.Empty, AliasFrontmatterKey = string.Empty };
        var plugin = new RedirectsPlugin(options, []);
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), cancellationToken);
        await plugin.FinalizeAsync(new(output.Root, []), cancellationToken);

        await Assert.That(Directory.GetFiles(output.Root)).IsEmpty();
    }

    /// <summary>The block list skips comments and blank aliases and never includes the end of frontmatter.</summary>
    /// <param name="closingRows">The remaining source after the aliases.</param>
    /// <param name="cancellationToken">Cancels fixture I/O and plugin execution.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("---\nbody")]
    [Arguments("title: Test\n---\nbody")]
    [Arguments("   ")]
    public async Task DiscoverAsync_AliasBlockWithComments_UsesOnlyNonblankListEntries(string closingRows, CancellationToken cancellationToken)
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(
            Path.Combine(input.Root, PageFileName),
            $"---\n# frontmatter\naliases:\n  # notes\n  - ''\n  - '   '\n  - 'guide\\old'\n{closingRows}",
            cancellationToken);

        var plugin = new RedirectsPlugin();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), cancellationToken);
        await plugin.FinalizeAsync(new(output.Root, []), cancellationToken);

        var expected = Path.Combine(output.Root, GuideDirectory, AliasFileName);
        var files = Directory.GetFiles(output.Root, "*.html", SearchOption.AllDirectories);
        await Assert.That(files.Length).IsEqualTo(1);
        await Assert.That(files).Contains(expected);
        await Assert.That(await File.ReadAllTextAsync(expected, cancellationToken)).Contains("/page.html");
    }

    /// <summary>An opening delimiter without any metadata does not add redirects.</summary>
    /// <param name="cancellationToken">Cancels fixture I/O and plugin execution.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_FrontmatterOpenerAtEof_SkipsAliases(CancellationToken cancellationToken)
    {
        using RedirectsTempDir input = new();
        using RedirectsTempDir output = new();
        await File.WriteAllTextAsync(Path.Combine(input.Root, PageFileName), "---", cancellationToken);

        var plugin = new RedirectsPlugin();
        await plugin.DiscoverAsync(new(input.Root, output.Root, [], new()), cancellationToken);
        await plugin.FinalizeAsync(new(output.Root, []), cancellationToken);

        await Assert.That(Directory.GetFiles(output.Root)).IsEmpty();
    }

    /// <summary>Discovery uses the normal band and writing redirect stubs is deferred to the late band.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Priorities_DiscoveryAndFinalization_RunInTheirExpectedBands()
    {
        var plugin = new RedirectsPlugin();
        await Assert.That(plugin.DiscoverPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority.Band).IsEqualTo(PluginBand.Late);
    }

    /// <summary>Normalizes source separators and the Markdown suffix without changing Unicode path text.</summary>
    /// <param name="source">File path relative to the docs root.</param>
    /// <param name="expected">The rendered relative URL.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("guide\\n\u00e9.md", "guide/n\u00e9.html")]
    [Arguments("guide/page.MD", "guide/page.html")]
    [Arguments("guide\\attachment.txt", "guide/attachment.txt")]
    public async Task ToHtmlUrlBytes_SourceRelativePath_PreservesUrlText(string source, string expected)
    {
        var url = RedirectsPlugin.ToHtmlUrlBytes(source);
        await Assert.That(Encoding.UTF8.GetString(url)).IsEqualTo(expected);
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class RedirectsTempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="RedirectsTempDir"/> class.</summary>
        public RedirectsTempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-rd-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path to the scratch directory.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
