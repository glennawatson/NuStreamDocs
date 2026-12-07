// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Plugins;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Optimize.Tests;

/// <summary>Lifecycle method coverage for <c>OptimizePlugin</c> and <c>HtmlMinifyPlugin</c>.</summary>
public class OptimizePluginLifecycleTests
{
    /// <summary>OptimizePlugin.Name returns the registered string.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OptimizeName() =>
        await Assert.That(new OptimizePlugin().Name.SequenceEqual("optimize"u8)).IsTrue();

    /// <summary>OptimizePlugin.FinalizeAsync runs on an empty output dir.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OptimizeFinalizeAsync()
    {
        using ScratchDir temp = new();
        RecordingDiagnosticLogger logger = new();
        await new OptimizePlugin(OptimizeOptions.Default, logger).FinalizeAsync(new(temp.Root, []), CancellationToken.None);
        await Assert.That(logger.Messages).Contains("Optimize complete: 0 file(s) processed, 0 byte(s) saved");
    }

    /// <summary>HtmlMinifyPlugin.Name returns the registered string.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HtmlMinifyName() =>
        await Assert.That(new HtmlMinifyPlugin().Name.SequenceEqual("html-minify"u8)).IsTrue();

    /// <summary>Asset minification must precede compression and page HTML minification runs last after resolution.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PluginPriorities_PlaceMinificationBeforeCompression()
    {
        var assets = new AssetMinifyPlugin();
        var compression = new OptimizePlugin();
        var html = new HtmlMinifyPlugin();

        await Assert.That(assets.Name.SequenceEqual("asset-minify"u8)).IsTrue();
        await Assert.That(assets.FinalizePriority).IsEqualTo(new(PluginBand.Latest));
        await Assert.That(compression.FinalizePriority).IsEqualTo(new(PluginBand.Latest, 1));
        await Assert.That(html.PostResolvePriority).IsEqualTo(new(PluginBand.Latest));
        await Assert.That(html.NeedsRewrite("<p>  text</p>"u8)).IsTrue();
    }

    /// <summary>Finalizers leave a missing output root alone.</summary>
    /// <param name="cancellationToken">Cancellation for finalization.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FinalizeAsync_MissingOutput_DoesNotCreateDirectory(CancellationToken cancellationToken)
    {
        using ScratchDir temp = new();
        var output = Path.Combine(temp.Root, "output");

        await new OptimizePlugin().FinalizeAsync(new(output, []), cancellationToken);
        await new AssetMinifyPlugin().FinalizeAsync(new(output, []), cancellationToken);

        await Assert.That(Directory.Exists(output)).IsFalse();
    }

    /// <summary>Finalization shrinks regular scripts and skips empty assets and unsupported template literals.</summary>
    /// <param name="cancellationToken">Cancellation for file operations and finalization.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FinalizeAsync_MinifiesScriptsWithoutRewritingUnsupportedInputs(CancellationToken cancellationToken)
    {
        const string Script = "const a = 1;\n";
        const string Template = "const a = `\n   keep`;\n";
        using ScratchDir temp = new();
        var script = Path.Combine(temp.Root, "regular.js");
        var template = Path.Combine(temp.Root, "template.js");
        var empty = Path.Combine(temp.Root, "empty.css");
        var unchanged = Path.Combine(temp.Root, "unchanged.js");
        await File.WriteAllTextAsync(script, $"// discard\n   {Script}", cancellationToken);
        await File.WriteAllTextAsync(template, Template, cancellationToken);
        await File.WriteAllTextAsync(empty, string.Empty, cancellationToken);
        await File.WriteAllTextAsync(unchanged, Script, cancellationToken);

        await new AssetMinifyPlugin().FinalizeAsync(new(temp.Root, []), cancellationToken);

        await Assert.That(await File.ReadAllTextAsync(script, cancellationToken)).IsEqualTo(Script);
        await Assert.That(await File.ReadAllTextAsync(template, cancellationToken)).IsEqualTo(Template);
        await Assert.That(await File.ReadAllTextAsync(empty, cancellationToken)).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(unchanged, cancellationToken)).IsEqualTo(Script);
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-opt-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch directory.</summary>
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
