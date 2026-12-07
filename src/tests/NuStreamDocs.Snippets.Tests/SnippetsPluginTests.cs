// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Snippets.Tests;

/// <summary>Lifecycle / registration tests for <c>SnippetsPlugin</c>.</summary>
public class SnippetsPluginTests
{
    /// <summary>Small output capacity.</summary>
    private const int SmallOutputCapacity = 32;

    /// <summary>Large output capacity.</summary>
    private const int LargeOutputCapacity = 64;

    /// <summary>Text of the auto-appended snippet.</summary>
    private const string FollowText = "FOLLOW";

    /// <summary>Text of the plain page fixture.</summary>
    private const string PlainPageText = "plain page";

    /// <summary>Initial bytes written to the build-scoped cache fixture.</summary>
    private const string OriginalCacheText = "first";

    /// <summary>Gets the plain page fixture bytes.</summary>
    private static ReadOnlySpan<byte> PlainPage => "plain page"u8;

    /// <summary>Gets the include directive for the build-scoped cache fixture.</summary>
    private static ReadOnlySpan<byte> CacheMarker => "--8<-- \"cache.md\""u8;

    /// <summary>Gets the ordinary include directive used by the plugin fixtures.</summary>
    private static ReadOnlySpan<byte> IncludeMarker => "--8<-- \"include.md\""u8;

    /// <summary>Named sections contain prose mentioning the end marker, expand nested files, and respect auto-append opt-out.</summary>
    /// <param name="cancellationToken">Cancellation for source files and plugin configuration.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task PreRender_GeneratedSectionsAndAppend_KeepOnlyTheRequestedContent(CancellationToken cancellationToken)
    {
        const int Samples = 72;
        const string SectionFile = "section.md";
        var names = Gen.String[Gen.Char['a', 'z'], 1, 16];
        await Gen.Select(names, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (name, windowsNewline, indentMarker, optOut) =>
            {
                using var temp = new TempDir();
                var newline = windowsNewline ? "\r\n" : "\n";
                var literal = $"Example {name} <!-- @endsection --> remains visible.{newline}";
                var nested = $"Inner café {name}.{newline}";
                var indentation = indentMarker ? "  \t" : string.Empty;
                var section = $"Header{newline}<!-- @section {name} -->{newline}{literal}--8<-- \"inner.md\"{newline}{indentation}<!-- @endsection -->{newline}Tail";
                await File.WriteAllTextAsync(Path.Combine(temp.Root, SectionFile), section, cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(temp.Root, "inner.md"), nested, cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(temp.Root, "footer.md"), $"Footer {name}.", cancellationToken);
                var plugin = new SnippetsPlugin(temp.Root, [[.. "footer.md"u8]]);
                await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellationToken);

                var prefix = optOut ? "---\nsnippets_auto_append: false\n---\n" : string.Empty;
                var page = $"{prefix}--8<-- \"{SectionFile}#{name}\"\nTail of page.";
                var suffix = optOut ? string.Empty : $"\n\nFooter {name}.";
                var expected = $"{prefix}{literal}{nested}Tail of page.{suffix}";
                await Assert.That(RunPreRender(plugin, Encoding.UTF8.GetBytes(page))).IsEqualTo(expected);
            },
            iter: Samples);
    }

    /// <summary>Parallel pages can fill the same build-scoped cache without changing their independent expansions.</summary>
    /// <param name="cancellationToken">Cancellation for source files and parallel rendering.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PreRender_ParallelColdPages_KeepTheirOwnExpansion(CancellationToken cancellationToken)
    {
        const int PageCount = 96;
        const int WorkerCount = 8;
        using var temp = new TempDir();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "common.md"), "Shared\n", cancellationToken);
        var inputs = new byte[PageCount][];
        var outputs = new string[PageCount];
        for (var index = 0; index < PageCount; index++)
        {
            var name = $"piece-{index}.md";
            var body = $"--8<-- \"common.md\"\nPage {index}.\n";
            await File.WriteAllTextAsync(Path.Combine(temp.Root, name), body, cancellationToken);
            inputs[index] = Encoding.UTF8.GetBytes($"--8<-- \"{name}\"\n--8<-- \"common.md\"");
        }

        var plugin = new SnippetsPlugin();
        await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellationToken);
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = WorkerCount };
        await Parallel.ForEachAsync(Enumerable.Range(0, PageCount), options, (index, _) =>
        {
            outputs[index] = RunPreRender(plugin, inputs[index]);
            return ValueTask.CompletedTask;
        });

        for (var index = 0; index < PageCount; index++)
        {
            await Assert.That(outputs[index]).IsEqualTo($"Shared\nPage {index}.\nShared\n");
        }
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new SnippetsPlugin().Name.SequenceEqual("snippets"u8)).IsTrue();

    /// <summary>Without configure being called the source passes through untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderPassesThroughBeforeConfigure()
    {
        SnippetsPlugin plugin = new();
        ArrayBufferWriter<byte> sink = new(SmallOutputCapacity);
        PagePreRenderContext ctx = new("p.md", "hello"u8, sink);
        plugin.PreRender(in ctx);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("hello");
    }

    /// <summary>Only flags pages containing include markers when auto-append is off.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewrite_DefaultOptions_OnlyFlagsIncludeMarkers()
    {
        SnippetsPlugin plugin = new();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.NeedsRewrite(PlainPage)).IsFalse();
        await Assert.That(plugin.NeedsRewrite(IncludeMarker)).IsTrue();
    }

    /// <summary>Reuses snippet bytes during one build and rereads them after configuration.</summary>
    /// <param name="cancellationToken">Token that cancels fixture I/O and configuration.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PreRender_Reconfigure_ClearsBuildScopedSnippetBytes(CancellationToken cancellationToken)
    {
        using TempDir temp = new();
        var file = Path.Combine(temp.Root, "cache.md");
        await File.WriteAllTextAsync(file, OriginalCacheText, cancellationToken);
        SnippetsPlugin plugin = new();
        BuildConfigureContext context = new(temp.Root, temp.Root, [], new());
        await plugin.ConfigureAsync(context, cancellationToken);

        await Assert.That(RunPreRender(plugin, CacheMarker)).IsEqualTo(OriginalCacheText);
        await File.WriteAllTextAsync(file, "updated", cancellationToken);
        await Assert.That(RunPreRender(plugin, CacheMarker)).IsEqualTo(OriginalCacheText);

        await plugin.ConfigureAsync(context, cancellationToken);
        await Assert.That(RunPreRender(plugin, CacheMarker)).IsEqualTo("updated");
    }

    /// <summary>ConfigureAsync captures the input root when no override is supplied.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureCapturesInputRoot()
    {
        using TempDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "include.md"), "spliced");

        SnippetsPlugin plugin = new();
        await plugin.ConfigureAsync(new(temp.Root, "/out", [], new()), CancellationToken.None);

        ArrayBufferWriter<byte> sink = new(LargeOutputCapacity);
        PagePreRenderContext ctx = new("page.md", IncludeMarker, sink);
        plugin.PreRender(in ctx);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("spliced");
    }

    /// <summary>Explicit base-directory override wins over the input root.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExplicitBaseDirectoryWins()
    {
        using TempDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "include.md"), "explicit");

        SnippetsPlugin plugin = new(temp.Root);
        await plugin.ConfigureAsync(new("/wrong", "/out", [], new()), CancellationToken.None);

        ArrayBufferWriter<byte> sink = new(LargeOutputCapacity);
        PagePreRenderContext ctx = new("page.md", IncludeMarker, sink);
        plugin.PreRender(in ctx);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("explicit");
    }

    /// <summary>UseSnippets() registers the default-base plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSnippetsRegisters()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseSnippets()).IsSameReferenceAs(builder);
    }

    /// <summary>UseSnippets(baseDir) registers the override-base plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSnippetsWithBaseRegisters()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseSnippets("/some/path")).IsSameReferenceAs(builder);
    }

    /// <summary>UseSnippets(baseDir) rejects a whitespace base directory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSnippetsRejectsWhitespaceBase()
    {
        DocBuilder builder = new();
        var ex = Assert.Throws<ArgumentException>(() => builder.UseSnippets("   "));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>Auto-append adds the snippet to the end of a page with no include markers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AutoAppendAddsSnippetToEveryPage()
    {
        using TempDir temp = new();
        var plugin = await ConfigureAutoAppendAsync(temp);

        await Assert.That(plugin.NeedsRewrite(PlainPage)).IsTrue();
        var output = RunPreRender(plugin, PlainPage);
        await Assert.That(output).StartsWith(PlainPageText);
        await Assert.That(output).EndsWith(FollowText);
    }

    /// <summary>Frontmatter opt-out leaves the page untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AutoAppendHonorsFrontmatterOptOut()
    {
        using TempDir temp = new();
        var plugin = await ConfigureAutoAppendAsync(temp);

        var output = RunPreRender(plugin, "---\nsnippets_auto_append: false\n---\nbody"u8);
        await Assert.That(output).DoesNotContain(FollowText);
    }

    /// <summary>UseSnippetsWithAutoAppend returns the same builder.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSnippetsWithAutoAppendRegisters()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseSnippetsWithAutoAppend([[.. "a.md"u8]])).IsSameReferenceAs(builder);
        await Assert.That(builder.UseSnippetsWithAutoAppend("/some/path", [[.. "a.md"u8]])).IsSameReferenceAs(builder);
    }

    /// <summary>Builds a configured plugin that auto-appends <c>follow.md</c>.</summary>
    /// <param name="temp">Scratch directory holding the snippet.</param>
    /// <returns>The configured plugin.</returns>
    private static async Task<SnippetsPlugin> ConfigureAutoAppendAsync(TempDir temp)
    {
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "follow.md"), FollowText);
        SnippetsPlugin plugin = new(temp.Root, [[.. "follow.md"u8]]);
        await plugin.ConfigureAsync(new(temp.Root, "/out", [], new()), CancellationToken.None);
        return plugin;
    }

    /// <summary>Runs one pre-render pass.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="source">Markdown source.</param>
    /// <returns>Rewritten markdown.</returns>
    private static string RunPreRender(SnippetsPlugin plugin, ReadOnlySpan<byte> source)
    {
        ArrayBufferWriter<byte> sink = new(LargeOutputCapacity);
        PagePreRenderContext ctx = new("auto.md", source, sink);
        IPagePreRenderPlugin preRender = plugin;
        preRender.PreRender(in ctx);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class TempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempDir"/> class.</summary>
        public TempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-sn-{Guid.NewGuid():N}");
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
                // Already gone.
            }
        }
    }
}
