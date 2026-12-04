// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Tests the construction and ownership contracts of curated navigation entries.</summary>
public class NavEntryFactoryTests
{
    /// <summary>Label of a section.</summary>
    private const string GuideTitle = "Guide";

    /// <summary>Landing page of a section.</summary>
    private const string IndexPath = "guide/index.md";

    /// <summary>Path of the first child document.</summary>
    private const string IntroPath = "guide/intro.md";

    /// <summary>Label of the first child document.</summary>
    private const string IntroTitle = "Intro";

    /// <summary>Gets the UTF-8 label of a section.</summary>
    private static ReadOnlySpan<byte> GuideTitleBytes => "Guide"u8;

    /// <summary>Gets the UTF-8 landing page of a section.</summary>
    private static ReadOnlySpan<byte> IndexPathBytes => "guide/index.md"u8;

    /// <summary>Leaf construction preserves paths and honors each overload's ownership.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeafOverloadsPreservePathsAndOwnership()
    {
        var title = "Café"u8.ToArray();
        var path = "guide/intro.md"u8.ToArray();
        var text = NavEntryFactory.Leaf(string.Empty, IntroPath);
        var array = NavEntryFactory.Leaf(title, path);
        var span = NavEntryFactory.Leaf(title.AsSpan(), path.AsSpan());

        title[0] = (byte)'D';
        path[0] = (byte)'b';
        await Assert.That(text.Title).IsEmpty();
        await Assert.That(text.Children).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(text.Path)).IsEqualTo(IntroPath);
        await Assert.That(array.IsSection).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(array.Title)).IsEqualTo("Dafé");
        await Assert.That(Encoding.UTF8.GetString(array.Path)).IsEqualTo("buide/intro.md");
        await Assert.That(Encoding.UTF8.GetString(span.Title)).IsEqualTo("Café");
        await Assert.That(Encoding.UTF8.GetString(span.Path)).IsEqualTo(IntroPath);
    }

    /// <summary>Every leaf overload rejects an empty path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeafWithoutPathIsRejected()
    {
        byte[] empty = [];
        var title = "Intro"u8.ToArray();
        await Assert.That(static () => NavEntryFactory.Leaf(IntroTitle, string.Empty)).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.Leaf(title, empty)).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.Leaf(title.AsSpan(), ReadOnlySpan<byte>.Empty)).Throws<ArgumentException>();
    }

    /// <summary>Sections keep their children and distinguish landing pages from pure groups.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionsPreserveChildrenAndLandingPage()
    {
        NavEntry[] children = [NavEntryFactory.Leaf(IntroTitle, IntroPath)];
        var title = GuideTitleBytes.ToArray();
        var index = IndexPathBytes.ToArray();
        var text = NavEntryFactory.Section(GuideTitle, children);
        var bytes = NavEntryFactory.Section(title, children);
        var textWithIndex = NavEntryFactory.SectionWithIndex(GuideTitle, IndexPath, children);
        var bytesWithIndex = NavEntryFactory.SectionWithIndex(title, index, children);

        await Assert.That(text.IsSection).IsTrue();
        await Assert.That(text.Path).IsEmpty();
        await Assert.That(bytes.Path).IsEmpty();
        await Assert.That(bytes.Children).IsSameReferenceAs(children);
        await Assert.That(bytes.Title).IsSameReferenceAs(title);
        await Assert.That(textWithIndex.Children).IsSameReferenceAs(children);
        await Assert.That(Encoding.UTF8.GetString(textWithIndex.Title)).IsEqualTo(GuideTitle);
        await Assert.That(Encoding.UTF8.GetString(textWithIndex.Path)).IsEqualTo(IndexPath);
        await Assert.That(bytesWithIndex.Path).IsSameReferenceAs(index);
        await Assert.That(bytesWithIndex.Children).IsSameReferenceAs(children);
    }

    /// <summary>Section constructors reject missing titles or children and missing designated landing pages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IncompleteSectionsAreRejected()
    {
        NavEntry[] children = [NavEntryFactory.Leaf(IntroTitle, IntroPath)];
        var title = GuideTitleBytes.ToArray();
        var path = IndexPathBytes.ToArray();
        byte[] empty = [];
        await Assert.That(() => NavEntryFactory.Section(string.Empty, children)).Throws<ArgumentException>();
        await Assert.That(static () => NavEntryFactory.Section(GuideTitle, [])).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.Section(empty, children)).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.Section(title, [])).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.SectionWithIndex(string.Empty, IndexPath, children)).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.SectionWithIndex(GuideTitle, string.Empty, children)).Throws<ArgumentException>();
        await Assert.That(static () => NavEntryFactory.SectionWithIndex(GuideTitle, IndexPath, [])).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.SectionWithIndex(empty, path, children)).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.SectionWithIndex(title, [], children)).Throws<ArgumentException>();
        await Assert.That(() => NavEntryFactory.SectionWithIndex(title, path, [])).Throws<ArgumentException>();
    }
}
