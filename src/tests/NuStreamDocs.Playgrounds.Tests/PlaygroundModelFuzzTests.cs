// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Playgrounds.Tests;

/// <summary>Models HTTP examples, sandbox providers, and options without connecting to a server.</summary>
public class PlaygroundModelFuzzTests
{
    /// <summary>Fixed seed for reproducible sampling.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum slug length.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Gets safe names for identifiers and URL paths.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Provider-specific embeds preserve title text and honor an explicit override.</summary>
    /// <param name="provider">Configured provider.</param>
    /// <param name="prefix">Expected prefix of its embed URL.</param>
    /// <param name="suffix">Expected suffix of its embed URL.</param>
    [Test]
    [Arguments("DoTnEtFiDdLe", "https://dotnetfiddle.net/Widget/", "")]
    [Arguments("StAcKbLiTz", "https://stackblitz.com/edit/", "?embed=1")]
    [Arguments("CoDePeN", "https://codepen.io/embed/", "")]
    [Arguments("JsFiDdLe", "https://jsfiddle.net/", "/embedded/")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ProvidersKeepTheirEmbedContract(string provider, string prefix, string suffix) =>
        Gen.Select(Words, Gen.Bool).Sample(
            (word, custom) => VerifySandbox(provider, prefix, suffix, word, custom),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Generated method, URL, headers and body survive the HTTP parser.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ParsedRequestMatchesTheGeneratedSpec() =>
        Gen.Select(Words, Words, Gen.Bool).Sample(VerifyRequest, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Rendered code needs programming-language escapes in addition to HTML entities.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void QuotedHeaderPreservesTheSnippetsStringLiteral() =>
        Words.Sample(VerifyQuotedSnippets, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Rendering mixed fences keeps the page order and applies the asset and interaction options independently.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MixedFencesKeepTheirOrderAndOptionSettings() =>
        Gen.Select(Words, Gen.Bool, Gen.Bool, Gen.Bool).Sample(VerifyPage, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Shell expansion characters remain literal while program string escapes stay correct.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task SnippetsDistinguishShellAndProgramStringEscapes()
    {
        const string program = "a\\\\b$c\u0060d";
        const string shell = "a\\\\b\\$c\\\u0060d";
        var source = "GET https://example.test/widgets\nX-Note: a\\b$c\u0060d"u8;
        ArrayBufferWriter<byte> output = new();
        new HttpRequestFenceHandler(PlaygroundsOptions.Default).Render(source, output);
        var text = WebUtility.HtmlDecode(Encoding.UTF8.GetString(output.WrittenSpan));
        await Assert.That(text).Contains($"-H \"X-Note: {shell}\"");
        await Assert.That(text).Contains($"TryAddWithoutValidation(\"X-Note\", \"{program}\")");
        await Assert.That(text).Contains($"headers: {{ \"X-Note\": \"{program}\" }}");
    }

    /// <summary>Checks sandbox URL resolution and accessible title escaping in the public fence handler.</summary>
    /// <param name="provider">Configured provider.</param>
    /// <param name="prefix">Expected provider URL prefix.</param>
    /// <param name="suffix">Expected provider URL suffix.</param>
    /// <param name="word">Generated slug.</param>
    /// <param name="custom">Whether to override the provider URL.</param>
    /// <returns>True when the output matches the model.</returns>
    private static bool VerifySandbox(string provider, string prefix, string suffix, string word, bool custom)
    {
        var overrideUrl = $"https://example.test/try/{word}?view=1&run=2";
        var overrideLine = custom ? $"\nsrc={overrideUrl}" : string.Empty;
        var source = $"provider={provider}\nid={word}\ntitle= Old\ntitle= Café & {word}{overrideLine}";
        var expectedUrl = custom ? $"https://example.test/try/{word}?view=1&amp;run=2" : $"{prefix}{word}{suffix}";
        ArrayBufferWriter<byte> output = new();
        new PlaygroundFenceHandler().Render(Encoding.UTF8.GetBytes(source), output);
        var html = Encoding.UTF8.GetString(output.WrittenSpan);
        return html.Contains($"src=\"{expectedUrl}\" title=\"Café &amp; {word}\"", StringComparison.Ordinal)
            && html.EndsWith($">Café &amp; {word}</figcaption></figure>", StringComparison.Ordinal);
    }

    /// <summary>Checks the request parser with both line ending forms and one invalid header line.</summary>
    /// <param name="word">Request path and body data.</param>
    /// <param name="value">Valid header value.</param>
    /// <param name="crlf">Whether to use CRLF separators.</param>
    /// <returns>True when all fields agree with the reference inputs.</returns>
    private static bool VerifyRequest(string word, string value, bool crlf)
    {
        var address = $"/docs/{word}?a=1&b=2";
        var body = $"\"{word}\"";
        var source = string.Join(crlf ? "\r\n" : "\n", $"pAtCh {address}", "invalid", $"X-Result: {value}", string.Empty, body);
        var spec = HttpRequestParser.Parse(Encoding.UTF8.GetBytes(source));
        return spec.Method.SequenceEqual("PATCH"u8)
            && Encoding.UTF8.GetString(spec.Url) == address
            && Encoding.UTF8.GetString(spec.Body) == body
            && HasSingleHeader(spec.HeaderLines, value);
    }

    /// <summary>Checks the one modeled header and requires no trailing header.</summary>
    /// <param name="headers">Raw header lines.</param>
    /// <param name="expected">Expected header value.</param>
    /// <returns>True when exactly the generated header is parsed.</returns>
    private static bool HasSingleHeader(ReadOnlySpan<byte> headers, string expected)
    {
        var cursor = 0;
        return HttpRequestParser.TryReadHeader(headers, ref cursor, out var name, out var value)
            && name.SequenceEqual("X-Result"u8)
            && Encoding.UTF8.GetString(value) == expected
            && !HttpRequestParser.TryReadHeader(headers, ref cursor, out _, out _);
    }

    /// <summary>Compares displayed snippet text to independently escaped header literals.</summary>
    /// <param name="word">The generated ETag suffix.</param>
    /// <returns>True when each of the three languages preserves the specified header.</returns>
    private static bool VerifyQuotedSnippets(string word)
    {
        var header = $"\"etag-{word}\"";
        var escaped = $"\\\"etag-{word}\\\"";
        var source = $"GET https://example.test/widgets\nIf-Match: {header}";
        ArrayBufferWriter<byte> sink = new();
        new HttpRequestFenceHandler(PlaygroundsOptions.Default).Render(Encoding.UTF8.GetBytes(source), sink);
        var text = WebUtility.HtmlDecode(Encoding.UTF8.GetString(sink.WrittenSpan));
        return text.Contains($"-H \"If-Match: {escaped}\"", StringComparison.Ordinal)
            && text.Contains($"TryAddWithoutValidation(\"If-Match\", \"{escaped}\")", StringComparison.Ordinal)
            && text.Contains($"headers: {{ \"If-Match\": \"{escaped}\" }}", StringComparison.Ordinal);
    }

    /// <summary>Checks mixed rendered fences and the metadata offered by the page plugin.</summary>
    /// <param name="word">Generated example slug.</param>
    /// <param name="reverse">Whether to put the sandbox before the request.</param>
    /// <param name="interactive">Whether Try-It controls are enabled.</param>
    /// <param name="assets">Whether to include widget assets.</param>
    /// <returns>True when all observable options and ordering agree with the model.</returns>
    private static bool VerifyPage(string word, bool reverse, bool interactive, bool assets)
    {
        const int stylesheetAndScriptCount = 2;
        var options = PlaygroundsOptions.Default.WithInteractiveTryIt(interactive).WithAssets(assets);
        var plugin = new PlaygroundsPlugin(options);
        var request = $"<pre><code class=\"language-http-request\">GET /{word}?a=1&amp;b=2</code></pre>";
        var sandbox = $"<pre><code class=\"language-playground\">id={word}\ntitle=Sandbox &amp; {word}</code></pre>";
        var source = reverse ? $"left{sandbox}middle{request}right" : $"left{request}middle{sandbox}right";
        ArrayBufferWriter<byte> sink = new();
        PagePostRenderContext context = new("page.md", default, Encoding.UTF8.GetBytes(source), sink);
        plugin.PostRender(in context);
        var html = Encoding.UTF8.GetString(sink.WrittenSpan);
        var requestAt = html.IndexOf("nd-http-playground", StringComparison.Ordinal);
        var sandboxAt = html.IndexOf("nd-code-playground", StringComparison.Ordinal);
        var enabledAssets = interactive ? stylesheetAndScriptCount : 1;
        return requestAt >= 0 && sandboxAt >= 0 && (sandboxAt < requestAt) == reverse
            && html.Contains($"data-url=\"/{word}?a=1&amp;b=2\"", StringComparison.Ordinal)
            && html.Contains("nd-http-tryit", StringComparison.Ordinal) == interactive
            && plugin.StaticAssets.Length == (assets ? enabledAssets : 0);
    }
}
