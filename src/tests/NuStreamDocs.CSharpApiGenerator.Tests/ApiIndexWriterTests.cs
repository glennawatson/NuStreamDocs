// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Pins <see cref="ApiIndexWriter.BuildBytes"/> on the rendered shape and the <see cref="ApiIndexWriter.IsInfraDirectory"/> infra-name filter.</summary>
public class ApiIndexWriterTests
{
    /// <summary>Index Order used by the test cases.</summary>
    private const int IndexOrder = 2;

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
                    var namespaces = new byte[labels.Length][];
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
                            namespaces[i] = Encoding.UTF8.GetBytes(name);
                            _ = expected.Append("- [`").Append(name).Append("`](").Append(name).Append("/)\n");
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
        byte[][] namespaces =
        [
            "Akavache"u8.ToArray(),
            "ReactiveUI"u8.ToArray(),
            "Splat"u8.ToArray()
        ];

        var contents = Encoding.UTF8.GetString(ApiIndexWriter.BuildBytes(namespaces, [], [], null));

        await Assert.That(contents).StartsWith("# API Reference\n\n");
        await Assert.That(contents).Contains("## Namespaces\n\n");
        await Assert.That(contents).Contains("- [`Akavache`](Akavache/)");
        await Assert.That(contents).Contains("- [`ReactiveUI`](ReactiveUI/)");
        await Assert.That(contents).Contains("- [`Splat`](Splat/)");

        var akavacheIdx = contents.IndexOf("Akavache`", StringComparison.Ordinal);
        var reactiveIdx = contents.IndexOf("ReactiveUI`", StringComparison.Ordinal);
        var splatIdx = contents.IndexOf("Splat`", StringComparison.Ordinal);
        await Assert.That(akavacheIdx).IsLessThan(reactiveIdx);
        await Assert.That(reactiveIdx).IsLessThan(splatIdx);
    }

    /// <summary>Custom title and intro bytes are emitted between the heading and the namespace list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildBytesHonoursCustomTitleAndIntro()
    {
        byte[][] namespaces = ["Foo.Bar"u8.ToArray()];
        var contents =
            Encoding.UTF8.GetString(
                ApiIndexWriter.BuildBytes(
                    namespaces,
                    "Custom Title"u8,
                    "Custom intro paragraph."u8,
                    null));

        await Assert.That(contents).StartsWith("# Custom Title\n\n");
        await Assert.That(contents).Contains("Custom intro paragraph.\n\n");
        await Assert.That(contents).Contains("- [`Foo.Bar`](Foo.Bar/)");
    }

    /// <summary>An <c>Order:</c> value emits a YAML frontmatter block ahead of the heading.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildBytesEmitsOrderFrontmatterBlock()
    {
        byte[][] namespaces = ["Foo"u8.ToArray()];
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
        byte[][] namespaces = ["Foo"u8.ToArray()];
        var contents = Encoding.UTF8.GetString(ApiIndexWriter.BuildBytes(namespaces, [], [], null));

        await Assert.That(contents).DoesNotContain("Order:");
        await Assert.That(contents).StartsWith("# API Reference");
    }

    /// <summary><see cref="ApiIndexWriter.IsInfraDirectory"/> matches the well-known infra folder names and rejects everything else.</summary>
    /// <param name="name">Folder name candidate.</param>
    /// <param name="expected">Expected predicate result.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("lib", true)]
    [Arguments("refs", true)]
    [Arguments("cache", true)]
    [Arguments("_global", true)]
    [Arguments("Splat", false)]
    [Arguments("ReactiveUI", false)]
    [Arguments("Lib", false)]
    public async Task IsInfraDirectoryMatchesKnownFolderNames(string name, bool expected) =>
        await Assert.That(ApiIndexWriter.IsInfraDirectory(Encoding.UTF8.GetBytes(name))).IsEqualTo(expected);
}
