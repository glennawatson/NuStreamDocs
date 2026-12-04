// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Checks curated hierarchy and open navigation against generated authoring inputs.</summary>
public class NavModelTests
{
    /// <summary>Number of generated samples per property.</summary>
    private const int Samples = 200;

    /// <summary>Largest generated title length.</summary>
    private const int TitleLimit = 16;

    /// <summary>Largest generated group or page count.</summary>
    private const int EntriesLimit = 8;

    /// <summary>Generated indexed sections map to contiguous breadth-first ranges without changing sibling order or Unicode titles.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Test]
    public void CuratedSectionsKeepAuthoredStructure() =>
        Gen.String[Gen.Char['α', 'ω'], 1, TitleLimit].Array[1, EntriesLimit].Array[1, EntriesLimit].Sample(
            CheckCuratedTree,
            iter: Samples);

    /// <summary>Open navigation uses authored .pages order and labels instead of filesystem enumeration order.</summary>
    /// <returns>Async test.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Test]
    public Task OpenNavRespectsAuthoredOrder() =>
        Gen.String[Gen.Char['α', 'ω'], 1, TitleLimit].Array[1, EntriesLimit].SampleAsync(
            static titles => CheckOpenTreeAsync(titles, CancellationToken.None),
            iter: Samples);

    /// <summary>Generated .pages models retain unquoted paths, map labels, visibility and sort flags.</summary>
    [Test]
    public void PagesOverridesKeepAllFields()
    {
        var text = Gen.String[Gen.Char['a', 'z'], 1, TitleLimit];
        Gen.Select(text, text.Array[1, EntriesLimit], Gen.Bool, Gen.Bool).Sample(
            CheckPagesModel,
            iter: Samples);
    }

    /// <summary>Synthetic navigation only includes visible pages, preserving their order keys and authored labels.</summary>
    [Test]
    public void SyntheticMetadataControlsVisibilityAndOrder()
    {
        var titles = Gen.String[Gen.Char['α', 'ω'], 1, TitleLimit];
        Gen.Select(titles, Gen.Bool).Array[0, EntriesLimit].Sample(CheckSyntheticTree, iter: Samples);
    }

    /// <summary>Generated remote Markdown paths survive local URL rewriting and are escaped as HTML attributes.</summary>
    [Test]
    public void ExternalLinksRetainRemotePaths()
    {
        var word = Gen.String[Gen.Char['a', 'z'], 1, TitleLimit];
        Gen.Select(word, Gen.Bool, Gen.Bool).Sample(CheckExternalLink, iter: Samples);
    }

    /// <summary>Checks the generated hierarchy against the documented layout of its flat tree.</summary>
    /// <param name="titles">Generated page titles per section.</param>
    /// <returns>True when the flat tree preserves the model.</returns>
    private static bool CheckCuratedTree(string[][] titles)
    {
        var entries = new NavEntry[titles.Length];
        for (var section = 0; section < titles.Length; section++)
        {
            var directory = $"section-{section}";
            var headings = titles[section];
            var children = new NavEntry[headings.Length];
            for (var page = 0; page < children.Length; page++)
            {
                children[page] = NavEntryFactory.Leaf(headings[page], $"{directory}/{PagePath(page)}");
            }

            entries[section] = NavEntryFactory.SectionWithIndex(directory, $"{directory}/index.md", children);
        }

        var root = CuratedNavBuilder.Build(".", entries);
        var (flat, active) = NavTreeFlattener.FlattenWithActive(root, root.Children[^1].Children[^1]);
        var slots = flat.Nodes;
        if (slots[0] is not { ParentIndex: -1, IsSection: true, FirstChildIndex: 1 } || slots[0].ChildCount != titles.Length)
        {
            return false;
        }

        var offset = 1 + titles.Length;
        for (var section = 0; section < titles.Length; section++)
        {
            if (!MatchesSection(slots, section, offset, titles[section]))
            {
                return false;
            }

            offset += titles[section].Length;
        }

        return slots.Length == offset && active == offset - 1;
    }

    /// <summary>Writes generated files and checks that navigation keeps authored overrides.</summary>
    /// <param name="titles">Generated title labels.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when every navigation child matches its authored entry.</returns>
    private static async Task<bool> CheckOpenTreeAsync(string[] titles, CancellationToken cancellationToken)
    {
        using var fixture = TempDocsTree.Create();
        StringBuilder pages = new("nav:\n");
        for (var index = 0; index < titles.Length; index++)
        {
            var file = PagePath(titles.Length - 1 - index);
            _ = pages.Append("  - ").Append(titles[index]).Append(": ").AppendLine(file);
            await File.WriteAllTextAsync(Path.Combine(fixture.Root, file), "# Original title\n", cancellationToken);
        }

        await File.WriteAllTextAsync(Path.Combine(fixture.Root, ".pages"), pages.ToString(), cancellationToken);
        var root = NavTreeBuilder.Build(fixture.Root, NavOptions.Default);
        if (root.Children.Length != titles.Length)
        {
            return false;
        }

        for (var index = 0; index < titles.Length; index++)
        {
            var child = root.Children[index];
            if (Encoding.UTF8.GetString(child.Title) != titles[index] || child.RelativePath.Value != PagePath(titles.Length - 1 - index))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Renders a generated external link and compares to an independently assembled HTML href.</summary>
    /// <param name="page">Remote page stem.</param>
    /// <param name="secure">Whether the URL uses HTTPS.</param>
    /// <param name="directoryUrls">Whether local pages use directory URLs.</param>
    /// <returns>True when both renderers preserve the original URL.</returns>
    private static bool CheckExternalLink(string page, bool secure, bool directoryUrls)
    {
        var scheme = secure ? "https" : "http";
        var url = $"{scheme}://example.test/{page}.md?title={page}&format=raw";
        var expected = $"href=\"{scheme}://example.test/{page}.md?title={page}&amp;format=raw\"";
        var root = CuratedNavBuilder.Build(".", [NavEntryFactory.Leaf(page, url)], directoryUrls);
        var tree = NavTreeFlattener.Flatten(root);
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderFull(tree, -1, writer);
        var sidebar = Encoding.UTF8.GetString(writer.WrittenSpan);
        writer.ResetWrittenCount();
        NavRenderer.RenderTabs(tree, -1, writer);
        var tabs = Encoding.UTF8.GetString(writer.WrittenSpan);
        return sidebar.Contains(expected, StringComparison.Ordinal) && tabs.Contains(expected, StringComparison.Ordinal);
    }

    /// <summary>Parses an authored .pages override and compares it to the generated input.</summary>
    /// <param name="title">Section title.</param>
    /// <param name="paths">Page stems.</param>
    /// <param name="hide">Whether to hide the section.</param>
    /// <param name="reverse">Whether to reverse ordering.</param>
    /// <returns>True when all fields round trip.</returns>
    private static bool CheckPagesModel(string title, string[] paths, bool hide, bool reverse)
    {
        StringBuilder yaml = new();
        _ = yaml.Append("title: '").Append(title).Append("'\nhide: ").Append(hide ? "yes" : "no")
            .Append("\norder: ").Append(reverse ? "desc" : "asc").AppendLine().AppendLine("nav:");
        foreach (var path in paths)
        {
            _ = yaml.Append("  - ").Append(title).Append(": ").Append(path).AppendLine(".md");
        }

        var parsed = PagesFileReader.Parse(Encoding.UTF8.GetBytes(yaml.ToString()));
        if ((Encoding.UTF8.GetString(parsed.Title), parsed.Hide, parsed.ReverseOrder, parsed.OrderedEntries.Length)
            != (title, hide, reverse, paths.Length))
        {
            return false;
        }

        for (var index = 0; index < paths.Length; index++)
        {
            var entry = parsed.OrderedEntries[index];
            if (Encoding.UTF8.GetString(entry.Title) != title || Encoding.UTF8.GetString(entry.Path) != $"{paths[index]}.md")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks the visible synthetic pages and explicit order of their generated source metadata.</summary>
    /// <param name="pages">Generated title and hidden flag for each source page.</param>
    /// <returns>True when visible fields match their input.</returns>
    private static bool CheckSyntheticTree((string Title, bool Hidden)[] pages)
    {
        var entries = new SyntheticNavEntry[pages.Length];
        for (var index = 0; index < pages.Length; index++)
        {
            var page = pages[index];
            entries[index] = new($"generated/{PagePath(index)}", Encoding.UTF8.GetBytes(page.Title), pages.Length - index, page.Hidden);
        }

        var root = SyntheticNavGrafter.Graft(new([], default, true, []), entries, false);
        var actual = root.Children is [var group] ? group.Children : [];
        var count = 0;
        for (var index = pages.Length - 1; index >= 0; index--)
        {
            var page = pages[index];
            if (page.Hidden)
            {
                continue;
            }

            if (count >= actual.Length || Encoding.UTF8.GetString(actual[count].Title) != page.Title
                || actual[count].RelativePath.Value != $"generated/{PagePath(index)}")
            {
                return false;
            }

            count++;
        }

        return actual.Length == count;
    }

    /// <summary>Checks the flat section metadata and its direct page slots.</summary>
    /// <param name="slots">Flat slots.</param>
    /// <param name="section">Section's authored position.</param>
    /// <param name="offset">Expected first child position.</param>
    /// <param name="titles">Expected page titles.</param>
    /// <returns>True when the section and children match.</returns>
    private static bool MatchesSection(NavTreeNode[] slots, int section, int offset, string[] titles)
    {
        var slot = slots[section + 1];
        if (slot is not { ParentIndex: 0, IsSection: true } || slot.FirstChildIndex != offset
            || slot.ChildCount != titles.Length || Encoding.UTF8.GetString(slot.IndexUrlBytes) != $"section-{section}/index.html")
        {
            return false;
        }

        for (var page = 0; page < titles.Length; page++)
        {
            var child = slots[offset + page];
            if (child is not { FirstChildIndex: -1, ChildCount: 0, IsSection: false } || child.ParentIndex != section + 1
                || child.RelativePath.Value != $"section-{section}/{PagePath(page)}" || Encoding.UTF8.GetString(child.Title) != titles[page])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Creates a deterministic relative path for a generated page.</summary>
    /// <param name="index">Page position.</param>
    /// <returns>Markdown filename.</returns>
    private static string PagePath(int index) => $"page-{index}.md";
}
