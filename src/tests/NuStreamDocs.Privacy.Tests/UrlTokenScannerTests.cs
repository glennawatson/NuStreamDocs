// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Privacy.Bytes;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Checks parser boundaries and identical ownership rules for repeated asset references.</summary>
public class UrlTokenScannerTests
{
    /// <summary>Gets the local directory used by the registry.</summary>
    private static ReadOnlySpan<byte> Assets => "assets"u8;

    /// <summary>Verifies truncation and malformed attribute syntax do not publish URLs.</summary>
    /// <param name="html">Malformed or truncated HTML.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<img src")]
    [Arguments("<img src =")]
    [Arguments("<img src = unquoted")]
    [Arguments("<img src='https://cdn.test/missing.png")]
    [Arguments("<img src='https://cdn.test/bad path.png'>")]
    [Arguments("<img srcset")]
    [Arguments("<img srcset invalid>")]
    [Arguments("<img srcset =")]
    [Arguments("<img srcset = unquoted")]
    [Arguments("<img srcset = 'https://cdn.test/missing.png 2x")]
    [Arguments("<link rel='stylesheet' href='https://cdn.test/missing.css'")]
    [Arguments("<link href='https://cdn.test/role-missing.css'>")]
    [Arguments("<style")]
    [Arguments("<styleX>")]
    [Arguments("<style media='print'")]
    [Arguments("<style>")]
    public async Task RewriteAndAudit_MalformedTokens_DoNotRegister(string html)
    {
        var input = Encoding.UTF8.GetBytes(html);
        HostFilter filter = new(null, null);
        ExternalAssetRegistry registry = new([.. Assets]);
        ConcurrentDictionary<byte[], byte> audited = new(ByteArrayComparer.Instance);

        var output = ExternalUrlScanner.Rewrite(input, registry, filter);
        ExternalUrlScanner.Audit(input, filter, audited);

        await Assert.That(output.AsSpan().SequenceEqual(input)).IsTrue();
        await Assert.That(registry.Count).IsEqualTo(0);
        await Assert.That(audited).IsEmpty();
    }

    /// <summary>Verifies site metadata keeps its external URL, even when it looks like an asset.</summary>
    /// <param name="html">Metadata element containing an external URL.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<link property=\"og:url\" rel=\"preload\" href=\"https://example.test/page\">")]
    [Arguments("<link property='OG:URL' rel='preload' href='https://example.test/page'>")]
    [Arguments("<link name=\"twitter:url\" rel=\"preload\" href=\"https://example.test/page\">")]
    [Arguments("<link name='twitter:url' rel='preload' href='https://example.test/page'>")]
    [Arguments("<link rel=\"canonical\" src=\"https://example.test/page\">")]
    [Arguments("<link rel='canonical' src='https://example.test/page'>")]
    public async Task RewriteAndAudit_CanonicalOrSocialMetadata_KeepExternalUrl(string html)
    {
        var source = Encoding.UTF8.GetBytes(html);
        HostFilter filter = new(null, null);
        ExternalAssetRegistry registry = new([.. Assets]);
        ConcurrentDictionary<byte[], byte> audited = new(ByteArrayComparer.Instance);

        var rewritten = ExternalUrlScanner.Rewrite(source, registry, filter);
        ExternalUrlScanner.Audit(source, filter, audited);

        await Assert.That(rewritten.AsSpan().SequenceEqual(source)).IsTrue();
        await Assert.That(registry.Count).IsEqualTo(0);
        await Assert.That(audited).IsEmpty();
    }

    /// <summary>Does not mistake a long ordinary image description for a metadata marker.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_LongAttributeBeforeSource_StillLocalizesImage()
    {
        const int DescriptionLength = 300;
        var html = Encoding.UTF8.GetBytes($"<img alt='{new string('X', DescriptionLength)}' src='https://example.test/x.png'>");
        ExternalAssetRegistry registry = new([.. Assets]);

        var output = ExternalUrlScanner.Rewrite(html, registry, new(null, null));

        await Assert.That(Encoding.UTF8.GetString(output)).Contains("src='/assets/");
        await Assert.That(registry.Count).IsEqualTo(1);
    }

    /// <summary>Verifies invalid, relative and filtered CSS URLs do not cause a style rewrite.</summary>
    /// <param name="css">CSS fragment to scan.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("url(")]
    [Arguments("url( ")]
    [Arguments("url(/relative.png)")]
    [Arguments("url(http://cdn.test/blocked.png)")]
    [Arguments("url('https://example.test/unterminated")]
    [Arguments("url(https://example.test/unterminated")]
    [Arguments("url('https://example.test/missing.png'")]
    [Arguments("url('https://example.test/invalid.png' !)")]
    public async Task RewriteCss_UnsupportedOrInvalidToken_LeavesDestinationUnchanged(string css)
    {
        HostFilter filter = new(PrivacyTestHelpers.Utf8("cdn.test"), null);
        ExternalAssetRegistry registry = new([.. Assets]);
        UrlRewriteContext context = new(filter, registry);
        ArrayBufferWriter<byte> sink = new();

        var changed = CssUrlBytes.RewriteInto(Encoding.UTF8.GetBytes(css), context, sink);

        await Assert.That(changed).IsFalse();
        await Assert.That(sink.WrittenCount).IsEqualTo(0);
        await Assert.That(registry.Count).IsEqualTo(0);
    }

    /// <summary>Verifies that src, srcset and inline CSS share an owned key without aliasing the page input.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RewriteAndAudit_RepeatedAssetAndSparseSrcset_ShareOneOwnedKey()
    {
        const string Url = "https://example.test/item.png";
        byte[] input =
        [
            .. "<img src='https://example.test/item.png' srcset=' , https://example.test/item.png 1x, https://skip.test/other.png 2x,'>"u8,
            .. "<style>x{background:url(https://example.test/item.png);}</style>"u8,
        ];
        HostFilter filter = new(PrivacyTestHelpers.Utf8("skip.test"), null);
        ExternalAssetRegistry registry = new([.. Assets]);
        ConcurrentDictionary<byte[], byte> audited = new(ByteArrayComparer.Instance);

        ExternalUrlScanner.Audit(input, filter, audited);
        ExternalUrlScanner.Audit(input, filter, audited);
        var first = ExternalUrlScanner.Rewrite(input, registry, filter);
        var next = ExternalUrlScanner.Rewrite(input, registry, filter);
        Array.Fill(input, (byte)'X');

        await Assert.That(audited.Count).IsEqualTo(1);
        await Assert.That(audited.AsUtf8Lookup().ContainsKey("https://example.test/item.png"u8)).IsTrue();
        await Assert.That(registry.Count).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(registry.UrlsSnapshot()[0])).IsEqualTo(Url);
        await Assert.That(next.AsSpan().SequenceEqual(first)).IsTrue();
        var localPath = Encoding.UTF8.GetString(registry.EntriesSnapshot()[0].LocalPath);
        await Assert.That(Encoding.UTF8.GetString(first))
            .IsEqualTo($"<img src='/{localPath}' srcset=' , /{localPath} 1x, https://skip.test/other.png 2x,'><style>x{{background:url(/{localPath});}}</style>");
    }

    /// <summary>Verifies direct pass entry points write complete HTML only when a token changed.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RewriteInto_MatchingTokens_EmitFullInputWithOnlyUrlsReplaced()
    {
        HostFilter filter = new(null, null);
        ExternalAssetRegistry registry = new([.. Assets]);
        UrlRewriteContext context = new(filter, registry);
        ArrayBufferWriter<byte> sink = new();
        var path = Encoding.UTF8.GetString(registry.GetOrAdd("https://example.test/x.png"u8));

        var foundAttribute = AssetAttributeBytes.RewriteInto("<img src='https://example.test/x.png'>!"u8, context, sink);
        await Assert.That(foundAttribute).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo($"<img src='/{path}'>!");
        sink.Clear();

        var foundSrcset = SrcsetBytes.RewriteInto("<img srcset='https://example.test/x.png 2x'>!"u8, context, sink);
        await Assert.That(foundSrcset).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo($"<img srcset='/{path} 2x'>!");
        sink.Clear();

        var foundStyle = InlineStyleBlockBytes.RewriteInto("<STYLE>#x{background:url(https://example.test/x.png)}</STYLE>!"u8, context, sink);
        await Assert.That(foundStyle).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo($"<STYLE>#x{{background:url(/{path})}}</STYLE>!");
        sink.Clear();

        var foundNoStyle = InlineStyleBlockBytes.RewriteInto("<style>#x{color:red}</style>!"u8, context, sink);
        await Assert.That(foundNoStyle).IsFalse();
        await Assert.That(sink.WrittenCount).IsEqualTo(0);
    }
}
