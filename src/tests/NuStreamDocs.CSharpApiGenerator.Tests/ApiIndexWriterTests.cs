// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Tests namespace landing-page detection and the generated API index.</summary>
public class ApiIndexWriterTests
{
    /// <summary>Index Order used by the test cases.</summary>
    private const int IndexOrder = 2;

    /// <summary>Expected link count across direct and consolidated fixtures.</summary>
    private const int ExpectedCollectedLinkCount = 3;

    /// <summary>Generated index pages preserve ordered namespace links, UTF-8 text, and optional metadata.</summary>
    /// <param name="cancellationToken">Cancellation for generating namespace fixtures.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void IndexPageMatchesTheNavigationModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, 18].Array[0, 24], Gen.Bool, Gen.Bool, Gen.Bool, Gen.Int)
            .Sample(
                (labels, hasTitle, hasIntroduction, hasOrder, order) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var title = hasTitle ? "API Café" : string.Empty;
                    var introduction = hasIntroduction ? "Types de données" : string.Empty;
                    var namespaces = new ApiIndexWriter.NamespaceLink[labels.Length];
                    var expected = new StringBuilder();
                    if (labels.Length is not 0)
                    {
                        if (hasOrder)
                        {
                            _ = expected.Append("---\nOrder: ").Append(order.ToString(CultureInfo.InvariantCulture)).Append("\n---\n\n");
                        }

                        _ = expected.Append("# ").Append(hasTitle ? title : "API Reference").Append("\n\n");
                        if (hasIntroduction)
                        {
                            _ = expected.Append(introduction).Append("\n\n");
                        }

                        _ = expected.Append("## Namespaces\n\n");
                        for (var i = 0; i < labels.Length; i++)
                        {
                            var name = $"Documentation.Café.N{labels[i]}";
                            var path = $"Package/Documentation/Café/N{labels[i]}/index.md";
                            namespaces[i] = new(Encoding.UTF8.GetBytes(name), path);
                            _ = expected.Append("- [`").Append(name).Append("`](").Append(path).Append(")\n");
                        }
                    }

                    var page = ApiIndexWriter.BuildBytes(namespaces, Encoding.UTF8.GetBytes(title), Encoding.UTF8.GetBytes(introduction), hasOrder ? order : null);

                    return Encoding.UTF8.GetString(page) == expected.ToString();
                },
                seed: "0000007mYRGG",
                iter: 192,
                threads: 1);

    /// <summary>An empty namespace list short-circuits to a zero-length payload.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildBytesReturnsEmptyForEmptyNamespaceList()
    {
        var bytes = ApiIndexWriter.BuildBytes([], [], [], null);
        await Assert.That(bytes.Length).IsEqualTo(0);
    }

    /// <summary>The default title is emitted when no title is supplied, and bullets render in caller-supplied order.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildBytesEmitsDefaultTitleAndNamespaceBullets()
    {
        ApiIndexWriter.NamespaceLink[] namespaces =
        [
            new("Sample.Z"u8.ToArray(), "Package/Sample/Z/index.md"),
            new("Sample.Y"u8.ToArray(), "Package/Sample/Y/index.md"),
            new("Sample.X"u8.ToArray(), "Package/Sample/X/index.md")
        ];

        var contents = Encoding.UTF8.GetString(ApiIndexWriter.BuildBytes(namespaces, [], [], null));

        await Assert.That(contents).StartsWith("# API Reference\n\n");
        await Assert.That(contents).Contains("## Namespaces\n\n");
        await Assert.That(contents).Contains("- [`Sample.Z`](Package/Sample/Z/index.md)");
        await Assert.That(contents).Contains("- [`Sample.Y`](Package/Sample/Y/index.md)");
        await Assert.That(contents).Contains("- [`Sample.X`](Package/Sample/X/index.md)");

        var first = contents.IndexOf("Sample.Z`", StringComparison.Ordinal);
        var second = contents.IndexOf("Sample.Y`", StringComparison.Ordinal);
        var third = contents.IndexOf("Sample.X`", StringComparison.Ordinal);
        await Assert.That(first).IsLessThan(second);
        await Assert.That(second).IsLessThan(third);
    }

    /// <summary>Custom title and intro bytes are emitted between the heading and the namespace list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildBytesHonoursCustomTitleAndIntro()
    {
        ApiIndexWriter.NamespaceLink[] namespaces = [new("Foo.Bar"u8.ToArray(), "Package/Foo/Bar/index.md")];
        var contents =
            Encoding.UTF8.GetString(
                ApiIndexWriter.BuildBytes(
                    namespaces,
                    "Custom Title"u8,
                    "Custom intro paragraph."u8,
                    null));

        await Assert.That(contents).StartsWith("# Custom Title\n\n");
        await Assert.That(contents).Contains("Custom intro paragraph.\n\n");
        await Assert.That(contents).Contains("- [`Foo.Bar`](Package/Foo/Bar/index.md)");
    }

    /// <summary>An <c>Order:</c> value emits a YAML frontmatter block ahead of the heading.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildBytesEmitsOrderFrontmatterBlock()
    {
        ApiIndexWriter.NamespaceLink[] namespaces = [new("Foo"u8.ToArray(), "Package/Foo/index.md")];
        var contents = Encoding.UTF8.GetString(ApiIndexWriter.BuildBytes(namespaces, [], [], IndexOrder));
        var minimum = Encoding.UTF8.GetString(ApiIndexWriter.BuildBytes(namespaces, [], [], int.MinValue));

        await Assert.That(contents).StartsWith("---\nOrder: 2\n---\n\n# API Reference");
        await Assert.That(minimum).StartsWith("---\nOrder: -2147483648\n---\n\n# API Reference");
    }

    /// <summary>Calling without an <c>Order:</c> writes no frontmatter.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildBytesWithoutOrderHasNoFrontmatter()
    {
        ApiIndexWriter.NamespaceLink[] namespaces = [new("Foo"u8.ToArray(), "Package/Foo/index.md")];
        var contents = Encoding.UTF8.GetString(ApiIndexWriter.BuildBytes(namespaces, [], [], null));

        await Assert.That(contents).DoesNotContain("Order:");
        await Assert.That(contents).StartsWith("# API Reference");
    }

    /// <summary>Only namespace landing pages contribute links, and the label comes from the heading.</summary>
    /// <param name="path">Candidate emitted path.</param>
    /// <param name="markdown">Candidate emitted Markdown.</param>
    /// <param name="expected">The namespace label, or null when the page is not a namespace landing.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("Package/Guide/Examples/index.md", "# Guide.Examples namespace\n\nBody.", "Guide.Examples")]
    [Arguments("Package/Guide/Examples/index.md", "---\ntags:\n  - kind/namespace\n---\r\n\r\n# Guide.Examples namespace\n\nBody.", "Guide.Examples")]
    [Arguments("Package/Guide/Examples/index.md", "---\ntags:\n  - kind/namespace\n---\n", null)]
    [Arguments("Package/_global/index.md", "# (global) namespace\r\n", "(global)")]
    [Arguments("lib/Étude/index.md", "# Étude namespace", "Étude")]
    [Arguments("Package/index.md", "# Package package\n", null)]
    [Arguments("Package/Guide/Widget.md", "# Widget class\n", null)]
    [Arguments("Package/Guide/index.md", "# index class\n", null)]
    [Arguments("Package/Guide/index.md", "## Guide namespace\n", null)]
    [Arguments("Package/Guide/index.md", "#  namespace\n", null)]
    public async Task TryGetNamespaceLink_EmittedPages_UsesOnlyNamespaceHeadings(string path, string markdown, string? expected)
    {
        var found = ApiIndexWriter.TryGetNamespaceLink(path, Encoding.UTF8.GetBytes(markdown), out var link);
        await Assert.That(found).IsEqualTo(expected is not null);
        if (!found)
        {
            return;
        }

        await Assert.That(Encoding.UTF8.GetString(link.Name.Span)).IsEqualTo(expected);
        await Assert.That(link.Path.Value).IsEqualTo(path);
    }

    /// <summary>Consolidated package pages contribute anchored links for each namespace heading while ignoring non-namespace headings.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CollectNamespaceLinks_HandlesDirectAndConsolidatedPackagePages()
    {
        ConcurrentBag<ApiIndexWriter.NamespaceLink> links = [];

        ApiIndexWriter.CollectNamespaceLinks(
            "Pkg/Direct/index.md",
            "---\ntags:\n  - kind/namespace\n---\n\n# Direct namespace\n"u8.ToArray(),
            links);
        ApiIndexWriter.CollectNamespaceLinks(
            "Pkg/Widget.md",
            "---\ntags:\n  - kind/class\n---\n\n# Widget class\n"u8.ToArray(),
            links);
        ApiIndexWriter.CollectNamespaceLinks(
            "Pkg/Sub/index.md",
            "---\ntags:\n  - kind/class\n---\n\n# index class\n"u8.ToArray(),
            links);
        ApiIndexWriter.CollectNamespaceLinks(
            "Pkg/index.md",
            "# Pkg package\n\n## Ignored namespace {#ignored}\n"u8.ToArray(),
            links);
        ApiIndexWriter.CollectNamespaceLinks(
            "Consolidated/index.md",
            ("---\r\ntags:\r\n  - kind/package\r\n---\r\n\r\n# Consolidated package\r\n\r\n"u8
                + "## Alpha namespace {#alpha}\r\n##  namespace {#empty-name}\r\n## EmptySlug namespace {#}\r\n"u8
                + "## Dependencies\r\n### Widget class {#alpha-widget}\r\n## Beta.Core namespace {#beta-core}\r\n"u8).ToArray(),
            links);

        var ordered = links.ToArray();
        Array.Sort(ordered, static (a, b) => a.Name.Span.SequenceCompareTo(b.Name.Span));

        await Assert.That(ordered.Length).IsEqualTo(ExpectedCollectedLinkCount);
        await Assert.That(Encoding.UTF8.GetString(ordered[0].Name.Span)).IsEqualTo("Alpha");
        await Assert.That(ordered[0].Path.Value).IsEqualTo("Consolidated/index.md#alpha");
        await Assert.That(Encoding.UTF8.GetString(ordered[1].Name.Span)).IsEqualTo("Beta.Core");
        await Assert.That(ordered[1].Path.Value).IsEqualTo("Consolidated/index.md#beta-core");
        await Assert.That(Encoding.UTF8.GetString(ordered[2].Name.Span)).IsEqualTo("Direct");
        await Assert.That(ordered[2].Path.Value).IsEqualTo("Pkg/Direct/index.md");
    }
}
