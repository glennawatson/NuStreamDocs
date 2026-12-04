// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Direct tests for the previously private helpers in ExternalLinkValidator.</summary>
public class ExternalLinkValidatorHelperTests
{
    /// <summary>Expected Host Count used by the test cases.</summary>
    private const int ExpectedHostCount = 2;

    /// <summary>BucketByHost groups links by host, skipping URLs that aren't absolute.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BucketByHostGroups()
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "page.html"),
            "<a href=\"https://a.test/x\">a</a><a href=\"https://A.test/y\">a2</a><a href=\"https://b.test/z\">b</a>");
        var corpus = await ValidationCorpus.BuildAsync(temp.Root, 1, CancellationToken.None);
        var bucketed = ExternalLinkValidator.BucketByHost(corpus);
        await Assert.That(bucketed.ContainsKey("a.test")).IsTrue();
        await Assert.That(bucketed.ContainsKey("b.test")).IsTrue();

        // Case-insensitive grouping
        await Assert.That(bucketed["a.test"].Count).IsEqualTo(ExpectedHostCount);
    }

    /// <summary>BucketByHost on an empty corpus returns an empty map.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BucketByHostEmpty()
    {
        using ScratchDir temp = new();
        var corpus = await ValidationCorpus.BuildAsync(temp.Root, 1, CancellationToken.None);
        await Assert.That(ExternalLinkValidator.BucketByHost(corpus).Count).IsEqualTo(0);
    }

    /// <summary>Incomplete HTTP URLs are skipped before grouping requests.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task InvalidAbsoluteUrlDoesNotEnterAHostBucket()
    {
        var page = ValidationCorpus.Scan("index.html"u8.ToArray(), "<a href=\"https://\">Broken</a>"u8);
        var corpus = ValidationCorpus.FromPages(new Dictionary<byte[], PageLinks> { [page.PageUrl] = page });
        await Assert.That(ExternalLinkValidator.BucketByHost(corpus)).IsEmpty();
    }

    /// <summary>BuildPipeline returns a non-null pipeline for default options.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildPipelineConstructs()
    {
        await using var limiter = ExternalLinkPipelineFactory.CreateHostLimiter(ExternalLinkValidatorOptions.Default);
        var pipeline = ExternalLinkPipelineFactory.Create(ExternalLinkValidatorOptions.Default, limiter);
        await Assert.That(pipeline).IsNotNull();
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-elv-{Guid.NewGuid():N}");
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
