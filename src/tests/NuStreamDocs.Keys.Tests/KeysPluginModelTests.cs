// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Security;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Keys.Tests;

/// <summary>Checks that shortcut syntax produces literal key labels without rewriting code.</summary>
public class KeysPluginModelTests
{
    /// <summary>Known aliases use their canonical display; custom keys preserve their label as text.</summary>
    /// <param name="cancellationToken">Cancellation for generated shortcuts.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PreRender_GeneratedShortcuts_RendersKeysButPreservesCode(CancellationToken cancellationToken)
    {
        const int Samples = 128;
        const int MaxLabelLength = 32;
        var names = Gen.String[Gen.Char['A', 'Z'], 1, MaxLabelLength];
        var suffixes = Gen.OneOf(string.Empty, "&", "<3", ">", "&copy;", "\"", "-É");
        var aliases = Gen.OneOf(("CONTROL", "ctrl", "Ctrl"), ("Option", "alt", "Alt"), ("RETURN", "enter", "Enter"), ("Left", "arrow-left", "←"));
        await Gen.Select(names, suffixes, aliases).SampleAsync(
            async (name, suffix, alias) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var label = $"Custom-{name}{suffix}";
                var shortcut = $"++{alias.Item1}+{label}++";
                var leading = $"`{shortcut}`\n\n```\n{shortcut}\n```\n\n";
                var classBytes = Encoding.UTF8.GetBytes(label.ToLowerInvariant());
                var className = new string(Array.ConvertAll(classBytes, static value => char.IsAsciiLetterOrDigit((char)value) ? (char)value : '-'));
                var expected = $"""
                    {leading}<span class="keys"><kbd class="key-{alias.Item2}">{alias.Item3}</kbd><span>+</span><kbd class="key-{className}">{SecurityElement.Escape(label)}</kbd></span>
                    """;

                var source = Encoding.UTF8.GetBytes(leading + shortcut);
                var plugin = new KeysPlugin();
                await Assert.That(plugin.NeedsRewrite(source)).IsTrue();
                var writer = new ArrayBufferWriter<byte>();
                PagePreRenderContext context = new("keys.md", source, writer);
                plugin.PreRender(in context);
                await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(expected);
            },
            iter: Samples);
    }
}
