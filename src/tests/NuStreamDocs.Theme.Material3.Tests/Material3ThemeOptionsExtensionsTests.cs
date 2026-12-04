// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Theme.Material3.Tests;

/// <summary>Behavior tests for <c>Material3ThemeOptionsExtensions</c>.</summary>
public class Material3ThemeOptionsExtensionsTests
{
    /// <summary>Gets the fixture CDN root.</summary>
    private static ReadOnlySpan<byte> CdnRootBytes => "https://cdn.md3"u8;

    /// <summary>Gets the fixture asset root.</summary>
    private static ReadOnlySpan<byte> AssetRootBytes => "/assets"u8;

    /// <summary>Gets the repository edit path.</summary>
    private static ReadOnlySpan<byte> EditPrefixBytes => "edit/main/docs"u8;

    /// <summary>Gets the fixture site URL.</summary>
    private static ReadOnlySpan<byte> SiteUrlBytes => "https://md3.example"u8;

    /// <summary>String overloads encode to UTF-8 once at the boundary.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StringOverloadsEncodeUtf8()
    {
        var updated = Material3ThemeOptions.Default
            .WithSiteName("MD3 Site")
            .WithSiteUrl("https://md3.example")
            .WithLanguage("en")
            .WithCopyright("(c)")
            .WithRepoUrl("https://github.com/owner/repo")
            .WithEditUri("edit/main/docs")
            .WithEmbeddedAssetRoot("/assets")
            .WithCdnRoot("https://cdn.md3");

        await Assert.That(updated.SiteName.AsSpan().SequenceEqual("MD3 Site"u8)).IsTrue();
        await Assert.That(updated.SiteUrl.AsSpan().SequenceEqual(SiteUrlBytes)).IsTrue();
        await Assert.That(updated.Language.AsSpan().SequenceEqual("en"u8)).IsTrue();
        await Assert.That(updated.Copyright.AsSpan().SequenceEqual("(c)"u8)).IsTrue();
        await Assert.That(updated.RepoUrl.AsSpan().SequenceEqual("https://github.com/owner/repo"u8)).IsTrue();
        await Assert.That(updated.EditUri.AsSpan().SequenceEqual(EditPrefixBytes)).IsTrue();
        await Assert.That(updated.EmbeddedAssetRoot.AsSpan().SequenceEqual(AssetRootBytes)).IsTrue();
        await Assert.That(updated.CdnRoot.AsSpan().SequenceEqual(CdnRootBytes)).IsTrue();
    }

    /// <summary>Byte overloads store the supplied array verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ByteOverloadsStoreVerbatim()
    {
        byte[] siteName = [.. "Verbatim"u8];
        byte[] logo = [.. "logo.svg"u8];
        byte[] favicon = [.. "icon.svg"u8];
        byte[] siteUrl = [.. SiteUrlBytes];
        byte[] language = [.. "de"u8];
        byte[] copyright = [.. "Example Copyright"u8];
        byte[] copyrightHtml = [.. "<small>Example</small>"u8];
        byte[] footer = [.. "partials/footer.html"u8];
        byte[] repoUrl = [.. "https://example.test/repo"u8];
        byte[] editUri = [.. EditPrefixBytes];
        byte[] assetRoot = [.. AssetRootBytes];
        byte[] cdnRoot = [.. CdnRootBytes];

        var updated = Material3ThemeOptions.Default
            .WithSiteName(siteName)
            .WithLogo(logo)
            .WithFavicon(favicon)
            .WithSiteUrl(siteUrl)
            .WithLanguage(language)
            .WithCopyright(copyright)
            .WithCopyrightHtml(copyrightHtml)
            .WithFooterPartial(footer)
            .WithRepoUrl(repoUrl)
            .WithEditUri(editUri)
            .WithEmbeddedAssetRoot(assetRoot)
            .WithCdnRoot(cdnRoot);

        await Assert.That(updated.SiteName).IsSameReferenceAs(siteName);
        await Assert.That(updated.Logo).IsSameReferenceAs(logo);
        await Assert.That(updated.Favicon).IsSameReferenceAs(favicon);
        await Assert.That(updated.SiteUrl).IsSameReferenceAs(siteUrl);
        await Assert.That(updated.Language).IsSameReferenceAs(language);
        await Assert.That(updated.Copyright).IsSameReferenceAs(copyright);
        await Assert.That(updated.CopyrightHtml).IsSameReferenceAs(copyrightHtml);
        await Assert.That(updated.FooterPartialPath).IsSameReferenceAs(footer);
        await Assert.That(updated.RepoUrl).IsSameReferenceAs(repoUrl);
        await Assert.That(updated.EditUri).IsSameReferenceAs(editUri);
        await Assert.That(updated.EmbeddedAssetRoot).IsSameReferenceAs(assetRoot);
        await Assert.That(updated.CdnRoot).IsSameReferenceAs(cdnRoot);
    }

    /// <summary>Footer settings copy borrowed path bytes and preserve the requested navigation scope.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FooterSettings_CopyPartialPathAndSelectSectionScope()
    {
        var scope = Material3ThemeOptions.Default
            .WithFooterPartial("footer.md"u8)
            .WithSectionScopedFooter(true);

        await Assert.That(scope.FooterPartialPath.AsSpan().SequenceEqual("footer.md"u8)).IsTrue();
        await Assert.That(scope.SectionScopedFooter).IsTrue();
    }

    /// <summary>Defaults are byte-shaped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultsAreShapedCorrectly()
    {
        var d = Material3ThemeOptions.Default;
        await Assert.That(d.SiteName.Length).IsEqualTo(0);
        await Assert.That(d.SiteUrl.Length).IsEqualTo(0);
        await Assert.That(d.Language.AsSpan().SequenceEqual("en"u8)).IsTrue();
        await Assert.That(d.EmbeddedAssetRoot.AsSpan().SequenceEqual(AssetRootBytes)).IsTrue();
        await Assert.That(d.CdnRoot.Length).IsEqualTo(0);
    }

    /// <summary><see cref="Material3ThemeOptions.ResolveAssetRoot"/> switches by <c>AssetSource</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ResolveAssetRootSwitchesByAssetSource()
    {
        var embedded = Material3ThemeOptions.Default;
        await Assert.That(embedded.ResolveAssetRoot().SequenceEqual(AssetRootBytes)).IsTrue();

        var cdn = embedded.WithCdnRoot("https://cdn.md3.example") with { AssetSource = Material3AssetSource.Cdn };
        await Assert.That(cdn.ResolveAssetRoot().SequenceEqual("https://cdn.md3.example"u8)).IsTrue();
    }

    /// <summary>The <see cref="ReadOnlySpan{T}"/> overloads accept <c>"..."u8</c> literals directly and copy the bytes into the option's storage.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SpanOverloadsAcceptU8LiteralsDirectly()
    {
        var updated = Material3ThemeOptions.Default
            .WithSiteName("MD3"u8)
            .WithSiteUrl(SiteUrlBytes)
            .WithLanguage("en"u8)
            .WithCopyright("(c)"u8)
            .WithRepoUrl("https://github.com/o/r"u8)
            .WithEditUri(EditPrefixBytes)
            .WithEmbeddedAssetRoot(AssetRootBytes)
            .WithCdnRoot(CdnRootBytes);

        await Assert.That(updated.SiteName.AsSpan().SequenceEqual("MD3"u8)).IsTrue();
        await Assert.That(updated.SiteUrl.AsSpan().SequenceEqual(SiteUrlBytes)).IsTrue();
        await Assert.That(updated.Language.AsSpan().SequenceEqual("en"u8)).IsTrue();
        await Assert.That(updated.Copyright.AsSpan().SequenceEqual("(c)"u8)).IsTrue();
        await Assert.That(updated.RepoUrl.AsSpan().SequenceEqual("https://github.com/o/r"u8)).IsTrue();
        await Assert.That(updated.EditUri.AsSpan().SequenceEqual(EditPrefixBytes)).IsTrue();
        await Assert.That(updated.EmbeddedAssetRoot.AsSpan().SequenceEqual(AssetRootBytes)).IsTrue();
        await Assert.That(updated.CdnRoot.AsSpan().SequenceEqual(CdnRootBytes)).IsTrue();
    }
}
