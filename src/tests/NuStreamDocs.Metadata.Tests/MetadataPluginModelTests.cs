// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Metadata.Tests;

/// <summary>Checks metadata hierarchy and exact Markdown splicing.</summary>
public class MetadataPluginModelTests
{
    /// <summary>Page, sidecar, and nearest directory win in that order, even without a final line break.</summary>
    /// <param name="cancellationToken">Cancellation for file writes, configuration, and generated inputs.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PreRender_GeneratedHierarchy_KeepsTheClosestValuesAndSeparateKeys(CancellationToken cancellationToken)
    {
        const int Samples = 64;
        const int MaxLabelLength = 16;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength];
        var endings = Gen.OneOf(string.Empty, "\n", "\r\n");
        await Gen.Select(labels, Gen.Bool, Gen.Bool, endings).SampleAsync(
            async (label, pageOwner, hasSidecar, ending) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var temp = TempTree.Create();
                var directory = Directory.CreateDirectory(Path.Combine(temp.Root, label)).FullName;
                var options = new MetadataOptions("_defaults.yaml", ".extra.yaml");
                const string PageFile = "article.md";
                var page = $"# Article {label}\n";
                var source = pageOwner ? $"---\nowner: page-{label}\n---\n{page}" : page;
                await File.WriteAllTextAsync(Path.Combine(temp.Root, options.DirectoryFileName), $"owner: root\nstatus: current-{label}\n", cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(directory, options.DirectoryFileName), $"owner: directory-{label}\ntags:\n  - {label}{ending}", cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(directory, PageFile), source, cancellationToken);
                if (hasSidecar)
                {
                    await File.WriteAllTextAsync(Path.Combine(directory, PageFile + options.SidecarSuffix), $"owner: sidecar-{label}\nreview: true{ending}", cancellationToken);
                }

                var plugin = new MetadataPlugin(options);
                await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellationToken);
                var writer = new ArrayBufferWriter<byte>();
                var bytes = Encoding.UTF8.GetBytes(source);
                await Assert.That(plugin.NeedsRewrite(bytes)).IsTrue();
                PagePreRenderContext context = new($"{label}/{PageFile}", bytes, writer);
                plugin.PreRender(in context);

                var owner = (pageOwner, hasSidecar) switch
                {
                    (true, _) => "page",
                    (_, true) => "sidecar",
                    _ => "directory",
                };
                var terminator = ending.Length == 0 ? "\n" : ending;
                var review = hasSidecar ? $"review: true{terminator}" : string.Empty;
                var expected = $"---\nowner: {owner}-{label}\n{review}tags:\n  - {label}{terminator}status: current-{label}\n---\n{page}";
                await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(expected);
            },
            iter: Samples);
    }
}
