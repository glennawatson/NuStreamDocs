// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using CsCheck;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Checks the public validators when pages have different kinds of references.</summary>
public class LinkValidationDispatchTests
{
    /// <summary>Both validators must see changes to a later page after an earlier empty result.</summary>
    /// <param name="cancellationToken">Cancels validation.</param>
    /// <returns>The diagnostic ownership checks.</returns>
    [Test]
    public Task LateReferencesAreNotSkipped(CancellationToken cancellationToken)
    {
        const int MaximumPages = 12;
        const int Samples = 32;
        return Gen.Select(Gen.Int[1, MaximumPages], Gen.Bool, Gen.Bool).SampleAsync(
            async (size, link, asset) =>
            {
                Dictionary<byte[], PageLinks> pages = [];
                for (var i = 0; i < size; i++)
                {
                    var url = Encoding.UTF8.GetBytes($"page-{i}.html");
                    pages.Add(url, ValidationCorpus.Scan(url, "<h1>Title</h1>"u8));
                }

                var site = ValidationCorpus.FromPages(pages);
                await Assert.That(await InternalLinkValidator.ValidateAsync(site, size, cancellationToken)).IsEmpty();
                await Assert.That(await AssetReferenceValidator.ValidateAsync(site, size, cancellationToken)).IsEmpty();

                var last = site.Pages[^1];
                site.Pages[^1] = last with
                {
                    InternalLinks = link ? ["absent.html"u8.ToArray()] : [],
                    InternalAssets = asset ? ["absent.png"u8.ToArray()] : [],
                };
                var links = await InternalLinkValidator.ValidateAsync(site, size, cancellationToken);
                var assets = await AssetReferenceValidator.ValidateAsync(site, size, cancellationToken);
                await Assert.That(links.Length).IsEqualTo(link ? 1 : 0);
                await Assert.That(assets.Length).IsEqualTo(asset ? 1 : 0);
                if (link)
                {
                    await Assert.That(links[0].Link.Value).IsEqualTo("absent.html");
                }

                if (asset)
                {
                    await Assert.That(assets[0].Link.Value).IsEqualTo("absent.png");
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>A canceled pass or invalid degree is not treated as a successful empty result.</summary>
    /// <param name="empty">Whether the site contains no pages or one page with no references.</param>
    /// <returns>The cancellation and argument checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task NoWorkPreservesFailurePrecedence(bool empty)
    {
        Dictionary<byte[], PageLinks> pages = [];
        if (!empty)
        {
            var url = "page.html"u8.ToArray();
            pages.Add(url, ValidationCorpus.Scan(url, []));
        }

        var site = ValidationCorpus.FromPages(pages);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var canceled = InternalLinkValidator.ValidateAsync(site, 1, cancellation.Token);
        await Assert.That(async () => await canceled).Throws<TaskCanceledException>();
        await Assert.That(canceled.IsCanceled).IsTrue();
        var invalid = AssetReferenceValidator.ValidateAsync(site, 0, cancellation.Token);
        var error = await Assert.That(async () => await invalid).Throws<ArgumentOutOfRangeException>();
        await Assert.That(error?.ParamName).IsEqualTo("parallelism");
    }

    /// <summary>A missing site or missing page still faults the returned validation task.</summary>
    /// <param name="cancellationToken">Cancels validation.</param>
    /// <returns>The task fault checks.</returns>
    [Test]
    public async Task MalformedInputsAreNotSuccessfulEmptyRuns(CancellationToken cancellationToken)
    {
        var missingSite = InternalLinkValidator.ValidateAsync(null!, 1, cancellationToken);
        await Assert.That(async () => await missingSite).Throws<NullReferenceException>();

        var url = "item.html"u8.ToArray();
        Dictionary<byte[], PageLinks> pages = new() { [url] = ValidationCorpus.Scan(url, []) };
        var site = ValidationCorpus.FromPages(pages);
        site.Pages[0] = null!;
        var missingPage = AssetReferenceValidator.ValidateAsync(site, 1, cancellationToken);
        await Assert.That(async () => await missingPage).Throws<NullReferenceException>();
    }
}
