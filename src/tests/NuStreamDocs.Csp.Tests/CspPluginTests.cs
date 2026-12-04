// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Csp.Tests;

/// <summary>Coverage for <see cref="CspPlugin"/>.</summary>
public class CspPluginTests
{
    /// <summary>Gets a rendered page with a head and an inline body script.</summary>
    private static ReadOnlySpan<byte> Page =>
        "<html><head><title>t</title></head><body><script>alert(1)</script><p>hi</p></body></html>"u8;

    /// <summary>The policy runs after unused stylesheet links are pruned.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRenderPriority_RunsAfterStylesheetPruning()
    {
        var priority = new CspPlugin().PostRenderPriority;

        await Assert.That(priority.Band).IsEqualTo(PluginBand.Latest);
        await Assert.That(priority.CompareTo(PageStylesheetPruner.PostRenderPriority)).IsGreaterThan(0);
    }

    /// <summary>The plugin splices a <c>&lt;meta http-equiv="Content-Security-Policy"&gt;</c> at the top of the head, with the page's inline script hashed in.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InjectsMetaAtStartOfHead()
    {
        var plugin = new CspPlugin();
        await Assert.That(plugin.Name.SequenceEqual("csp"u8)).IsTrue();
        await Assert.That(plugin.NeedsRewrite(Page)).IsTrue();

        var output = Run(plugin, Page);
        await Assert.That(output).StartsWith("<html><head><meta http-equiv=\"Content-Security-Policy\" content=\"");
        var hash = $"'sha256-{Convert.ToBase64String(SHA256.HashData("alert(1)"u8))}'";
        await Assert.That(output).Contains($"script-src 'self' {hash}");
        await Assert.That(output).Contains("default-src 'self'");
        await Assert.That(output).Contains("<p>hi</p>"); // body left intact
    }

    /// <summary>The policy goes after a leading <c>&lt;meta charset&gt;</c>, so the character set stays the first element, and before every stylesheet.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InjectsMetaAfterCharsetAndBeforeStylesheets()
    {
        var output = Run(
            new(),
            "<!doctype html><html lang=\"en\"><head class=\"x\">\n    <meta charset=\"utf-8\">\n    <link rel=\"stylesheet\" href=\"a.css\"></head><body></body></html>"u8);

        await Assert.That(output).StartsWith(
            "<!doctype html><html lang=\"en\"><head class=\"x\">\n    <meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\"");
        await Assert.That(output.IndexOf("Content-Security-Policy", StringComparison.Ordinal))
            .IsLessThan(output.IndexOf("<link", StringComparison.Ordinal));
    }

    /// <summary>A <c>&lt;header&gt;</c> before the head does not count as the head.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SkipsElementsThatOnlyStartWithHead()
    {
        var output = Run(new(), "<header></header><head><title>t</title></head>"u8);

        await Assert.That(output).StartsWith("<header></header><head><meta http-equiv=");
    }

    /// <summary>Uses the expected insertion point when the head is empty or its markup is incomplete.</summary>
    /// <param name="beforePolicy">The page bytes that precede the policy.</param>
    /// <param name="afterPolicy">The page bytes that follow the policy.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<head>", "</head>")]
    [Arguments("", "</head>")]
    [Arguments("<!doctype html>", "</head>")]
    [Arguments("<head", "</head>")]
    [Arguments("<head class=\"x\"", "</head>")]
    [Arguments("<head>", "<meta charset=\"utf-8\"</head>")]
    public async Task PostRender_EmptyOrIncompleteHead_PreservesMarkup(string beforePolicy, string afterPolicy)
    {
        var output = Run(new(), Encoding.UTF8.GetBytes(beforePolicy + afterPolicy));

        await Assert.That(output).StartsWith($"{beforePolicy}<meta http-equiv=");
        await Assert.That(output).EndsWith($"\n{afterPolicy}");
    }

    /// <summary>Hashes the inline stylesheet even when script hashing is disabled.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_StyleHashingOnly_AddsStyleDigest()
    {
        var options = CspOptions.Default.WithoutScriptHashing().WithInlineStyleHashing();
        var html = "<head><style>p { color: blue; }</style></head><body><script>const x = 1;</script></body>"u8;
        var output = Run(new(options), html);
        var hash = Convert.ToBase64String(SHA256.HashData("p { color: blue; }"u8));

        await Assert.That(output).Contains($"style-src 'self' 'sha256-{hash}'");
        await Assert.That(output).Contains("script-src 'self' 'unsafe-inline'");
    }

    /// <summary>Uses inline source keywords without adding hashes when both hash options are off.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_HashingDisabled_OmitsDigests()
    {
        var output = Run(new(CspOptions.Default.WithoutScriptHashing()), Page);

        await Assert.That(output).Contains("script-src 'self' 'unsafe-inline'");
        await Assert.That(output).DoesNotContain("sha256-");
    }

    /// <summary>Preserves configured quotation marks and ampersands inside the policy attribute.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_ExtraDirective_EscapesAttributeCharacters()
    {
        var options = CspOptions.Default.WithExtraDirective("example-name a&b\"c"u8);
        var output = Run(new(options), Page);

        await Assert.That(output).Contains("example-name a&amp;b&quot;c\">\n");
    }

    /// <summary>The meta policy leaves out the directives browsers ignore in a meta element, which would otherwise log console errors.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MetaPolicyOmitsHeaderOnlyDirectives()
    {
        var options = CspOptions.Default
            .WithReportUri("https://report.example/csp"u8)
            .WithExtraDirective("sandbox allow-scripts"u8)
            .AllowSource("frame-ancestors"u8, "https://parent.example"u8);

        var output = Run(new(options), Page);

        await Assert.That(output).DoesNotContain("frame-ancestors");
        await Assert.That(output).DoesNotContain("report-uri");
        await Assert.That(output).DoesNotContain("sandbox");
        await Assert.That(output).Contains("default-src 'self'");
    }

    /// <summary>Report-only mode emits the <c>-Report-Only</c> header.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReportOnlyMode()
    {
        var output = Run(new(CspOptions.Default.WithReportOnly()), Page);
        await Assert.That(output).Contains("<meta http-equiv=\"Content-Security-Policy-Report-Only\" content=\"");
    }

    /// <summary>A page with no <c>&lt;/head&gt;</c>, or a disabled plugin, passes the HTML through unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PassthroughCases()
    {
        await Assert.That(new CspPlugin().NeedsRewrite("<p>no head here</p>"u8)).IsFalse();
        await Assert.That(Run(new(), "<body><p>no head here</p></body>"u8)).IsEqualTo("<body><p>no head here</p></body>");
        await Assert.That(new CspPlugin(CspOptions.Default.Disable()).NeedsRewrite(Page))
            .IsFalse();
        await Assert.That(Run(new(CspOptions.Default.Disable()), Page)).IsEqualTo(Encoding.UTF8.GetString(Page));
    }

    /// <summary>Runs the post-render rewrite and returns the output as a string.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="html">Input HTML.</param>
    /// <returns>The rewritten HTML.</returns>
    private static string Run(CspPlugin plugin, ReadOnlySpan<byte> html)
    {
        ArrayBufferWriter<byte> sink = new();
        PagePostRenderContext ctx = new("page.md", default, html, sink);
        plugin.PostRender(in ctx);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
