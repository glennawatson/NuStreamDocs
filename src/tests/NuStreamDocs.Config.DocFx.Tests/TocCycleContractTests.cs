// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using CsCheck;

namespace NuStreamDocs.Config.DocFx.Tests;

/// <summary>Checks shared includes that also contain a back edge.</summary>
public class TocCycleContractTests
{
    /// <summary>A back edge omits its recursive children but preserves all sibling branches.</summary>
    /// <param name="cancellationToken">Cancels writes to generated TOC files.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedBackEdgesPreserveIndependentSubtrees(CancellationToken cancellationToken)
    {
        const int MaximumDepth = 8;
        const int Samples = 36;
        const int LastLevelEntries = 2;
        await Gen.Select(Gen.Int[1, MaximumDepth], Gen.Int[0, MaximumDepth], Gen.Int[1, MaximumDepth]).SampleAsync(
            async (depth, ancestorIndex, siblings) =>
            {
                using var tree = TempTocTree.Create();
                List<string> directories = [tree.Root];
                for (var i = 0; i < depth; i++)
                {
                    directories.Add(Directory.CreateDirectory(Path.Combine(directories[^1], "child")).FullName);
                    var count = i == 0 ? siblings : 1;
                    var yaml = new StringBuilder();
                    for (var branch = 0; branch < count; branch++)
                    {
                        _ = yaml.Append($"- name: level-{i}-{branch}\n  href: child/toc.yml\n");
                    }

                    await File.WriteAllTextAsync(Path.Combine(directories[i], DocFxTocReader.TocFileName), yaml.ToString(), cancellationToken);
                }

                var ancestor = directories[ancestorIndex % depth];
                var back = Path.GetRelativePath(directories[^1], ancestor).Replace('\\', '/');
                var last = $"- name: Back\n  href: {back}/\n- name: Leaf\n  href: kept.md";
                await File.WriteAllTextAsync(Path.Combine(directories[^1], DocFxTocReader.TocFileName), last, cancellationToken);
                var entries = DocFxTocReader.ReadTree(tree.Root);
                await Assert.That(entries.Length).IsEqualTo(siblings);
                for (var branch = 0; branch < siblings; branch++)
                {
                    var entry = entries[branch];
                    await Assert.That(Encoding.UTF8.GetString(entry.Title)).IsEqualTo($"level-0-{branch}");
                    for (var layer = 1; layer < depth; layer++)
                    {
                        await Assert.That(entry.Children).HasSingleItem();
                        entry = entry.Children[0];
                    }

                    await Assert.That(entry.Children.Length).IsEqualTo(LastLevelEntries);
                    await Assert.That(entry.Children[0].Children).IsEmpty();
                    await Assert.That(Encoding.UTF8.GetString(entry.Children[1].Title)).IsEqualTo("Leaf");
                    await Assert.That(Encoding.UTF8.GetString(entry.Children[1].Path)).EndsWith("kept.md");
                }
            },
            iter: Samples,
            threads: 1);
    }
}
