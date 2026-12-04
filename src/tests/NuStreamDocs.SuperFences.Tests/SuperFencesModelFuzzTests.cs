// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.SuperFences.Tests;

/// <summary>Models byte-exact handler dispatch and source preservation on mixed rendered pages.</summary>
public sealed class SuperFencesModelFuzzTests
{
    /// <summary>Fixed seed for generated block layouts.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Generated pages per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum complete blocks in a page.</summary>
    private const int MaxBlocks = 10;

    /// <summary>Independently rendered fixtures paired with their handler-input representation.</summary>
    private static readonly (string Html, string Plain)[] Bodies =
    [
        (string.Empty, string.Empty),
        ("Unescaped café", "Unescaped café"),
        ("&lt;tag&gt; &amp; &quot;ok&quot; &#39;x&#39;", """<tag> & "ok" 'x'"""),
        ("&amp;lt; &amp;#x1f331; &unknown;", "&lt; &#x1f331; &unknown;"),
    ];

    /// <summary>Configured handlers decode once and affect only recognized complete blocks.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task DispatchMatchesGeneratedBlockSequence(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, Bodies.Length - 1].Array[0, MaxBlocks], Gen.Bool, Gen.Bool).SampleAsync(
            (shapes, enable, tail) => VerifyPageAsync(shapes, enable, tail, cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Creates matching models before rendering through the plugin lifecycle.</summary>
    /// <param name="shapes">Block body variants.</param>
    /// <param name="enable">Whether to register the language with a handler.</param>
    /// <param name="unfinished">Whether to append one incomplete block.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>True when the rendered byte sequence matches its model.</returns>
    private static async Task<bool> VerifyPageAsync(int[] shapes, bool enable, bool unfinished, CancellationToken cancellationToken)
    {
        const string unchanged = """<p>prose</p><pre><code class="language-unregistered">&amp;</code></pre>""";
        const string opening = """<pre><code class="language-sample">""";
        var html = new StringBuilder(unchanged);
        var expected = new StringBuilder(unchanged);
        for (var index = 0; index < shapes.Length; index++)
        {
            var (encoded, plain) = Bodies[shapes[index]];
            var fence = $"{opening}{encoded}</code></pre>";
            _ = html.Append(fence).Append(unchanged);
            _ = expected.Append(enable ? $"<sample>{plain}</sample>" : fence).Append(unchanged);
        }

        if (unfinished)
        {
            _ = html.Append(opening).Append("unfinished");
            _ = expected.Append(opening).Append("unfinished");
        }

        var plugin = new SuperFencesPlugin();
        IPlugin[] plugins = enable ? [plugin, new SampleHandler()] : [plugin];
        await plugin.ConfigureAsync(new(default, default, plugins, new()), cancellationToken);
        return Render(plugin, html.ToString()) == expected.ToString();
    }

    /// <summary>Renders a page through the configured custom-fence plugin.</summary>
    /// <param name="plugin">Configured plugin.</param>
    /// <param name="html">Rendered HTML.</param>
    /// <returns>Rewritten HTML.</returns>
    private static string Render(SuperFencesPlugin plugin, string html)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new("fences.md", default, bytes, output);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Records what reached the custom handler's byte buffer.</summary>
    private sealed class SampleHandler : IPlugin, ICustomFenceHandler
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "sample-handler"u8;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Language => "sample"u8;

        /// <inheritdoc/>
        public void Render(ReadOnlySpan<byte> content, IBufferWriter<byte> writer)
        {
            writer.Write("<sample>"u8);
            writer.Write(content);
            writer.Write("</sample>"u8);
        }
    }
}
