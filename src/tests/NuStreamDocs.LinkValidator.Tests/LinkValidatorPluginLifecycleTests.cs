// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Lifecycle method coverage for <c>LinkValidatorPlugin</c>.</summary>
public class LinkValidatorPluginLifecycleTests
{
    /// <summary>Advisory and strict builds report the same broken target, but only strict mode fails the build.</summary>
    /// <param name="cancellationToken">Cancels file writes and validation.</param>
    /// <returns>The asynchronous validation checks.</returns>
    [Test]
    [NotInParallel]
    public async Task GeneratedBrokenTargetsFollowTheBuildDisposition(CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const int MaximumName = 18;
        const int FailureCode = 2;
        var previous = Environment.ExitCode;
        try
        {
            await Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaximumName], Gen.Bool).SampleAsync(
                async (name, strict) =>
                {
                    using var temp = new ScratchDir();
                    var target = $"{name}/missing.html";
                    await File.WriteAllTextAsync(Path.Combine(temp.Root, "index.html"), $"<a href=\"{target}\">Link</a>", cancellationToken);
                    Environment.ExitCode = 0;
                    var plugin = new LinkValidatorPlugin(LinkValidatorOptions.Default with { StrictInternal = strict });
                    await plugin.FinalizeAsync(new(temp.Root, []), cancellationToken);
                    await Assert.That(plugin.LastDiagnostics).HasSingleItem();
                    await Assert.That(plugin.LastDiagnostics[0].Link.Value).IsEqualTo(target);
                    await Assert.That(plugin.LastDiagnostics[0].Severity).IsEqualTo(strict ? LinkSeverity.Error : LinkSeverity.Warning);
                    await Assert.That(Environment.ExitCode).IsEqualTo(strict ? FailureCode : 0);
                },
                iter: Samples,
                threads: 1);
        }
        finally
        {
            Environment.ExitCode = previous;
        }
    }

    /// <summary>ConfigureAsync runs without error.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureAsync() =>
        await new LinkValidatorPlugin().ConfigureAsync(new("/in", "/out", [], new()), CancellationToken.None);

    /// <summary>FinalizeAsync drives the validator against an empty output tree.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FinalizeAsyncEmpty()
    {
        using ScratchDir temp = new();
        LinkValidatorPlugin plugin = new();
        await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(temp.Root, []), CancellationToken.None);
        await Assert.That(plugin.LastDiagnostics).IsNotNull();
    }

    /// <summary>RunAsync against an empty directory returns no diagnostics.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RunAsyncEmpty()
    {
        using ScratchDir temp = new();
        var diags = await new LinkValidatorPlugin().RunAsync(temp.Root, CancellationToken.None);
        await Assert.That(diags.Length).IsEqualTo(0);
    }

    /// <summary>Enabling the shared external client does not send a request when a site has no external links.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ExternalCheckingOfAnAllLocalSiteDoesNotRequireNetwork(CancellationToken cancellationToken)
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "index.html"), "<a href=\"/\">Home</a>", cancellationToken);
        var plugin = new LinkValidatorPlugin(LinkValidatorOptions.Default with { StrictExternal = true });
        var diagnostics = await plugin.RunAsync(temp.Root, cancellationToken);
        await Assert.That(diagnostics).IsEmpty();
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-lv-{Guid.NewGuid():N}");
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
