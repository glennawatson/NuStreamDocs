// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Constructor coverage for PrivacyDownloadException.</summary>
public class PrivacyDownloadExceptionTests
{
    /// <summary>Default ctor produces an empty failed-URL list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultCtor()
    {
        PrivacyDownloadException ex = new();
        await Assert.That(ex.FailedUrls.Length).IsEqualTo(0);
    }

    /// <summary>Message ctor preserves the message and yields an empty list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MessageCtor()
    {
        PrivacyDownloadException ex = new("download failed");
        await Assert.That(ex.Message).IsEqualTo("download failed");
        await Assert.That(ex.FailedUrls.Length).IsEqualTo(0);
    }

    /// <summary>Message + inner ctor preserves both.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MessageInnerCtor()
    {
        HttpRequestException inner = new("inner");
        PrivacyDownloadException ex = new("oops", inner);
        await Assert.That(ex.InnerException).IsEqualTo(inner);
    }

    /// <summary>Reports a count and first URL when more than one download fails.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Constructor_SeveralFailures_PreservesUrlsAndSummarizesFailureCount()
    {
        string[] urls = ["https://first.test/a.png", "https://second.test/b.png"];
        var exception = new PrivacyDownloadException(urls);

        await Assert.That(exception.Message).IsEqualTo("Privacy plugin: 2 external assets failed to download (first: https://first.test/a.png)");
        await Assert.That(exception.FailedUrls).IsSameReferenceAs(urls);
    }

    /// <summary>An empty URL is retained in a summary; a null element is not an empty URL.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task MultipleFailuresDistinguishEmptyAndNullFirstUrls()
    {
        var emptyUrl = new PrivacyDownloadException([string.Empty, "second"]);
        await Assert.That(emptyUrl.Message).IsEqualTo("Privacy plugin: 2 external assets failed to download (first: )");
        await Assert.That(static () => new PrivacyDownloadException([null!, "second"])).Throws<NullReferenceException>();
    }
}
