// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Tests navigation discovery when authoring metadata excludes or reorders source documents.</summary>
public class NavTreeDiscoveryTests
{
    /// <summary>Input path of the hidden Markdown page.</summary>
    private const string OrphanPath = "orphan.md";

    /// <summary>Files deliberately hidden from navigation are reported with or without a glob filter.</summary>
    /// <param name="useGlob">Whether to apply an include filter.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OrphanWarningsRespectTheConfiguredGlob(bool useGlob)
    {
        const string visible = "visible.md";
        const string ignored = "ignored.md";
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, OrphanPath), "---\nnot_in_nav: true\n---\n# Orphan", CancellationToken.None);
        const string otherOrphan = "private.md";
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, otherOrphan), "---\nnav_exclude: true\n---\n# Private", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, visible), string.Empty, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, ignored), "# Ignored", CancellationToken.None);
        var options = useGlob ? NavOptions.Default.WithIncludes(visible, OrphanPath, otherOrphan) : NavOptions.Default;
        RecordingLogger log = new();
        var root = NavTreeBuilder.Build(fixture.Root, options, log);

        const int unfilteredCount = 2;
        await Assert.That(root.Children.Length).IsEqualTo(useGlob ? 1 : unfilteredCount);
        await Assert.That(root.Children[^1].RelativePath.Value).IsEqualTo(visible);
        await Assert.That(Encoding.UTF8.GetString(root.Children[^1].Title)).IsEqualTo("Visible");
        await Assert.That(log.Pruned).Contains($"{OrphanPath}: frontmatter not_in_nav");
        await Assert.That(log.Orphans).Contains(OrphanPath);
        await Assert.That(log.Orphans).Contains(otherOrphan);
        await Assert.That(log.Orphans).DoesNotContain(ignored);
    }

    /// <summary>Nested .pages entries match directory names and extensionless paths, ignore repeats, and retain unlisted children.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NestedPagesOrderIgnoresDuplicateAndUnknownEntries()
    {
        const string guide = "guide";
        using var fixture = TempDocsTree.Create();
        var directory = Path.Combine(fixture.Root, guide);
        var section = Path.Combine(directory, "nested");
        _ = Directory.CreateDirectory(section);
        await File.WriteAllTextAsync(Path.Combine(directory, ".pages"), "nav:\n- renamed: nested\n- alpha\n- alpha\n- unknown\n", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(directory, "alpha.md"), "# Alpha", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(directory, "beta.md"), "# Beta", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(section, "leaf.md"), "# Leaf", CancellationToken.None);

        var root = NavTreeBuilder.Build(fixture.Root, NavOptions.Default);
        var children = root.Children[0].Children;
        const int expectedChildren = 3;
        await Assert.That(children.Length).IsEqualTo(expectedChildren);
        await Assert.That(children[0].IsSection).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(children[0].Title)).IsEqualTo("renamed");
        await Assert.That(children[1].RelativePath.Value).IsEqualTo("guide/alpha.md");
        await Assert.That(children[2].RelativePath.Value).IsEqualTo("guide/beta.md");
    }

    /// <summary>A hide flag applies to subsection listings, not to the navigation root itself.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RootPagesHideDoesNotHideTheWholeSite()
    {
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, ".pages"), "title: Root\nhide: true\n", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "only.md"), "# Discoverable", CancellationToken.None);
        var root = NavTreeBuilder.Build(fixture.Root, NavOptions.Default);
        await Assert.That(root.IsSection).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(root.Title)).IsEqualTo("Root");
        await Assert.That(root.Children.Length).IsEqualTo(1);
    }

    /// <summary>Records pruning and orphan warnings without writing diagnostics externally.</summary>
    private sealed class RecordingLogger : ILogger
    {
        /// <summary>Event ID for a pruned file.</summary>
        private const int PrunedEvent = 4003;

        /// <summary>Event ID for an orphan file.</summary>
        private const int OrphanEvent = 4005;

        /// <summary>Records pruning reasons.</summary>
        private readonly List<string> _pruned = [];

        /// <summary>Records orphan paths.</summary>
        private readonly List<string> _orphans = [];

        /// <summary>Gets the messages for files omitted during discovery.</summary>
        public string Pruned => string.Join('|', _pruned);

        /// <summary>Gets the orphan filenames reported after discovery.</summary>
        public string[] Orphans => [.. _orphans];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (eventId.Id is PrunedEvent)
            {
                _pruned.Add(formatter(state, exception));
            }

            if (eventId.Id is OrphanEvent)
            {
                _orphans.Add(formatter(state, exception).Replace("Nav orphan: ", string.Empty, StringComparison.Ordinal));
            }
        }
    }
}
