// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Mermaid.Tests;

/// <summary>Models Mermaid’s code wrapper, source text and browser initialization options.</summary>
public class MermaidModelFuzzTests
{
    /// <summary>Fixed starting seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Generated examples per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum identifier length.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Maximum generated diagrams per page.</summary>
    private const int MaximumDiagrams = 8;

    /// <summary>Opening tag emitted for a Mermaid diagram.</summary>
    private const string DiagramOpen = """<pre class="mermaid">""";

    /// <summary>Opening tag for a default Mermaid code fence.</summary>
    private const string LegacyOpen = """<pre><code class="language-mermaid">""";

    /// <summary>Gets markup-safe diagram labels and path components.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Default Mermaid fences are retagged without changing the already-escaped diagram body.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RetaggingOnlyChangesCompleteMermaidWrappers() =>
        Gen.Select(Words.Array[0, MaximumDiagrams], Gen.Bool).Sample(
            VerifyRetagging,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Direct fence content remains literal text inside the HTML element.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CustomFenceProtectsItsDiagramText() =>
        Words.Sample(VerifyCustomFence, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Generated script options control the URL and attribute but retain the runtime hooks.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void HeadOptionsKeepTheInitializationContract() =>
        Gen.Select(Words, Gen.Bool).Sample(VerifyHead, seed: Seed, iter: Samples, threads: 1);

    /// <summary>A final literal delimiter and an empty diagram still receive one complete wrapper.</summary>
    /// <param name="diagram">Unescaped diagram text.</param>
    /// <param name="encoded">Expected HTML text.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("node<", "node&lt;")]
    public async Task CustomFenceClosesTheWrapperAfterItsFinalByte(string diagram, string encoded)
    {
        ArrayBufferWriter<byte> output = new();
        ICustomFenceHandler handler = new MermaidPlugin();
        handler.Render(Encoding.UTF8.GetBytes(diagram), output);
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo($"{DiagramOpen}{encoded}</pre>");
    }

    /// <summary>Checks an ordered set of complete diagrams with a possible unfinished tail.</summary>
    /// <param name="labels">Generated diagram labels.</param>
    /// <param name="unfinished">Whether to append a diagram without a closing marker.</param>
    /// <returns>True when the actual output matches the generated HTML model.</returns>
    private static bool VerifyRetagging(string[] labels, bool unfinished)
    {
        const string control = """<pre><code class="language-text">Not Mermaid</code></pre>""";
        var source = new StringBuilder(control);
        var expected = new StringBuilder(control);
        foreach (var label in labels)
        {
            var body = $"graph TD\nA--&gt;B[Café &amp; {label}]";
            _ = source.Append(LegacyOpen).Append(body).Append("</code></pre><hr>");
            _ = expected.Append(DiagramOpen).Append(body).Append("</pre><hr>");
        }

        if (unfinished)
        {
            _ = source.Append(LegacyOpen).Append("incomplete");
            _ = expected.Append(LegacyOpen).Append("incomplete");
        }

        var bytes = Encoding.UTF8.GetBytes(source.ToString());
        MermaidPlugin plugin = new();
        if (plugin.NeedsRewrite(bytes) != (labels.Length > 0 || unfinished))
        {
            return false;
        }

        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new("diagrams.md", default, bytes, output);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan) == expected.ToString();
    }

    /// <summary>Checks that HTML delimiters inside Mermaid source do not become markup.</summary>
    /// <param name="label">Generated diagram label.</param>
    /// <returns>True when the output represents the exact diagram as element text.</returns>
    private static bool VerifyCustomFence(string label)
    {
        var source = $"graph TD\nA-->B[\"Café {label} <sample> &amp;\"]";
        var expected = $"{DiagramOpen}graph TD\nA-->B[\"Café {label} &lt;sample> &amp;amp;\"]</pre>";
        ArrayBufferWriter<byte> output = new();
        ICustomFenceHandler handler = new MermaidPlugin();
        handler.Render(Encoding.UTF8.GetBytes(source), output);
        return Encoding.UTF8.GetString(output.WrittenSpan) == expected;
    }

    /// <summary>Checks generated options against the runtime module script.</summary>
    /// <param name="word">Generated runtime path component.</param>
    /// <param name="optOut">Whether to emit the Cloudflare opt-out attribute.</param>
    /// <returns>True when expected head markup is present.</returns>
    private static bool VerifyHead(string word, bool optOut)
    {
        var url = $"/assets/{word}.mjs";
        var options = new MermaidOptions(optOut) { RuntimeUrl = Encoding.UTF8.GetBytes(url) };
        ArrayBufferWriter<byte> output = new();
        new MermaidPlugin(options).WriteHeadExtra(output);
        var actual = Encoding.UTF8.GetString(output.WrittenSpan);
        return actual.Contains($"import mermaid from \"{url}\";", StringComparison.Ordinal)
            && actual.Contains("data-cfasync=\"false\"", StringComparison.Ordinal) == optOut
            && actual.Contains("nstd:page-load", StringComparison.Ordinal)
            && actual.Contains("pre.mermaid:not([data-processed])", StringComparison.Ordinal);
    }
}
