// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Emoji.Tests;

/// <summary>Lifecycle / registration tests for <c>EmojiPlugin</c>.</summary>
public class EmojiPluginTests
{
    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 64;

    /// <summary>Reproducible starting point for generated Markdown.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Known spellings and the literal glyphs that users see.</summary>
    private static readonly (string Code, string Glyph)[] Glyphs =
    [
        ("rocket", "🚀"), ("tada", "🎉"), ("fire", "🔥"), ("+1", "👍"), ("-1", "👎"),
        ("airplane", "✈️"), ("face_with_spiral_eyes", "😵‍💫"), ("100", "💯"),
    ];

    /// <summary>Generated Markdown expands only known shortcodes outside fenced and inline code.</summary>
    /// <param name="cancellationToken">Cancellation for generating Markdown fixtures.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PreRenderMatchesTheMarkdownModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, Glyphs.Length - 1], Gen.Int[2, 4], Gen.Int[3, 6], Gen.Bool, Gen.String[Gen.Char.AlphaNumeric, 1, 16])
            .Sample(
                (index, inlineWidth, fenceWidth, tildeFence, label) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (code, glyph) = Glyphs[index];
                    var token = $":{code}:";
                    var inline = new string('`', inlineWidth);
                    var fence = new string(tildeFence ? '~' : '`', fenceWidth);
                    var protectedText = $"Café {label} {inline}one ` {token}{inline} :not_an_emoji_{label}:\n{fence}text\n{token}\n{fence}\n";
                    var source = Encoding.UTF8.GetBytes($"{token} | {protectedText}{token}");
                    var expanded = $"<span class=\"twemoji\">{glyph}</span>";
                    var expected = Encoding.UTF8.GetBytes($"{expanded} | {protectedText}{expanded}");
                    ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
                    PagePreRenderContext context = new("p.md", source, sink);
                    EmojiPlugin plugin = new();

                    plugin.PreRender(in context);

                    return plugin.NeedsRewrite(source) && sink.WrittenSpan.SequenceEqual(expected);
                },
                seed: Seed,
                iter: 256,
                threads: 1);

    /// <summary>The PreRender hook produces the same output as the rewriter.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderMatchesRewriter()
    {
        ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
        PagePreRenderContext ctx = new("p.md", "hi :rocket:"u8, sink);
        var plugin = new EmojiPlugin();
        var needsRewrite = plugin.NeedsRewrite(ctx.Source);
        plugin.PreRender(in ctx);

        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(needsRewrite).IsTrue();
        await Assert.That(plugin.NeedsRewrite("no shortcode"u8)).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan))
            .IsEqualTo("hi <span class=\"twemoji\">🚀</span>");
    }

    /// <summary>The plugin advertises a stable name.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new EmojiPlugin().Name.SequenceEqual("emoji"u8)).IsTrue();

    /// <summary>UseEmoji registers the plugin and returns the builder.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseEmojiRegisters()
    {
        DocBuilder builder = new();
        var returned = builder.UseEmoji();
        await Assert.That(returned).IsSameReferenceAs(builder);
    }
}
