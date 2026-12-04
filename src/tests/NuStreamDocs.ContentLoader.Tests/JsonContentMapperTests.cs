// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NuStreamDocs.ContentLoader.Tests;

/// <summary>Coverage for <see cref="JsonContentMapper"/> via the public mapping types.</summary>
public class JsonContentMapperTests
{
    /// <summary>Gets the route shared by slug-based mapping tests.</summary>
    private static ReadOnlySpan<byte> SlugRoute => "p/{slug}.md"u8;

    /// <summary>Control characters and backslashes cannot be used in decoded route fields.</summary>
    /// <param name="json">Records containing an unusable route and a normal route.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("""[{"slug":"a\u0000b"},{"slug":"valid"}]""")]
    [Arguments("""[{"slug":"a\\b"},{"slug":"valid"}]""")]
    public async Task Map_SkipsEscapedRouteControlsAndBackslashes(string json)
    {
        var pages = JsonContentMapper.Map(Encoding.UTF8.GetBytes(json), ContentMapping.ForRoute(SlugRoute), [], NullLogger.Instance);
        await Assert.That(pages).HasSingleItem();
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("p/valid.md");
    }

    /// <summary>A root-level JSON array maps to one page per object, with frontmatter and body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RootArrayMapsToPages()
    {
        const int ExpectedPageCount = 2;
        var json = """
                   [{"slug":"alpha","title":"Alpha","body":"# Alpha\n\nHello."},
                    {"slug":"beta","title":"Beta","body":"# Beta"}]
                   """u8;
        var mapping = ContentMapping.ForRoute("posts/{slug}.md"u8).WithBodyKey("body"u8);

        var pages = JsonContentMapper.Map([.. json], mapping, "test"u8, NullLogger.Instance);

        await Assert.That(pages.Length).IsEqualTo(ExpectedPageCount);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("posts/alpha.md");
        var first = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
        await Assert.That(first).Contains("title: \"Alpha\"");
        await Assert.That(first).Contains("slug: \"alpha\"");
        await Assert.That(first).DoesNotContain("body:");
        await Assert.That(first).Contains("# Alpha\n\nHello.");
        await Assert.That(first.TrimStart()).StartsWith("---");
    }

    /// <summary>A dotted collection pointer navigates into the document before iterating.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CollectionPointerNavigates()
    {
        var json = """{"unused":{"nested":[1]},"data":{"ignored":true,"items":[{"id":"x","title":"X"}]}}"""u8;
        var mapping = ContentMapping.ForRoute("k/{id}.md"u8).WithCollectionPointer("data.items"u8);

        var pages = JsonContentMapper.Map([.. json], mapping, "test"u8, NullLogger.Instance);

        await Assert.That(pages.Length).IsEqualTo(1);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("k/x.md");
    }

    /// <summary>A missing collection reports the loader name and the configured pointer.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Map_MissingCollection_ReportsWarning()
    {
        var logger = new WarningLogger();
        var mapping = ContentMapping.ForRoute(SlugRoute).WithCollectionPointer("données.posts"u8);

        var pages = JsonContentMapper.Map([.. "{}"u8], mapping, "catalogue"u8, logger);

        await Assert.That(pages).IsEmpty();
        await Assert.That(logger.Messages).HasSingleItem();
        await Assert.That(logger.Messages[0]).IsEqualTo("Content loader 'catalogue': collection pointer 'données.posts' did not resolve to a JSON array; no pages produced");
    }

    /// <summary>Multiple skipped entries each report a warning without dropping the valid entry.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Map_RepeatedSkippedEntries_ReportsEachWarning()
    {
        const int ExpectedWarnings = 2;
        var logger = new WarningLogger();
        var mapping = ContentMapping.ForRoute("café/{id}.md"u8);

        var pages = JsonContentMapper.Map([.. """[{}, {"id":7}, {"id":null}]"""u8], mapping, "catalogue"u8, logger);

        await Assert.That(pages.Length).IsEqualTo(1);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("café/7.md");
        await Assert.That(logger.Messages.Count).IsEqualTo(ExpectedWarnings);
        await Assert.That(logger.Messages[0]).Contains("Content loader 'catalogue': skipped an entry");
        await Assert.That(logger.Messages[0]).Contains("route template 'café/{id}.md' references a missing or non-scalar field");
        await Assert.That(logger.Messages[1]).IsEqualTo(logger.Messages[0]);
    }

    /// <summary>A frontmatter whitelist keeps only the named fields.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterWhitelist()
    {
        var json = """[{"slug":"a","title":"A","secret":"hidden"}]"""u8;
        var mapping = ContentMapping.ForRoute(SlugRoute).WithFrontmatterKeys([[.. "title"u8]]);

        var pages = JsonContentMapper.Map([.. json], mapping, "test"u8, NullLogger.Instance);
        var md = Encoding.UTF8.GetString(pages[0].MarkdownBytes);

        await Assert.That(md).Contains("title: \"A\"");
        await Assert.That(md).DoesNotContain("secret");
        await Assert.That(md).DoesNotContain("slug:");
    }

    /// <summary>An entry whose route template references a missing field is skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EntryWithoutRouteFieldIsSkipped()
    {
        var json = """[{"slug":"good","title":"G"},{"title":"no-slug"}]"""u8;
        var mapping = ContentMapping.ForRoute(SlugRoute);

        var pages = JsonContentMapper.Map([.. json], mapping, "test"u8, NullLogger.Instance);

        await Assert.That(pages.Length).IsEqualTo(1);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("p/good.md");
    }

    /// <summary>A collection pointer that does not resolve to an array yields no pages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BadCollectionPointerYieldsNothing()
    {
        var json = """{"data":{"items":"not-an-array"}}"""u8;
        var mapping = ContentMapping.ForRoute("k/{id}.md"u8).WithCollectionPointer("data.items"u8);

        var pages = JsonContentMapper.Map([.. json], mapping, "test"u8, NullLogger.Instance);
        await Assert.That(pages).IsEmpty();
    }

    /// <summary>A pointer with a missing or incorrectly shaped component produces no pages.</summary>
    /// <param name="json">Source JSON.</param>
    /// <param name="pointer">Collection pointer that cannot be resolved.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("[]", "data.items")]
    [Arguments("{\"data\":[]}", "data.items")]
    [Arguments("{\"data\":{}}", "data.items")]
    [Arguments("{\"data\":{}}", "data.")]
    public async Task Map_MissingOrMismatchedPointer_ReturnsEmpty(string json, string pointer)
    {
        var mapping = ContentMapping.ForRoute(SlugRoute).WithCollectionPointer(Encoding.UTF8.GetBytes(pointer));
        var pages = JsonContentMapper.Map(Encoding.UTF8.GetBytes(json), mapping, "test"u8, NullLogger.Instance);

        await Assert.That(pages).IsEmpty();
    }

    /// <summary>Uses numbers, booleans, and decoded strings in repeated route slots while skipping non-scalars.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Map_RepeatedScalarFieldsAndNonObjects_ProducesOnlySupportedScalars()
    {
        var json = """
            [false, [1], {"id":7,"enabled":true,"archived":false,"body":"Line\n"},
             {"id":{},"enabled":true,"archived":false}, {"id":"es\u0063aped","enabled":true,"archived":false}]
            """u8;
        var mapping = ContentMapping.ForRoute("entries/{id}/{enabled}/{id}/{archived}.md"u8).WithBodyKey("body"u8);
        var pages = JsonContentMapper.Map([.. json], mapping, "test"u8, NullLogger.Instance);

        const int ExpectedPages = 2;
        await Assert.That(pages.Length).IsEqualTo(ExpectedPages);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("entries/7/true/7/false.md");
        await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).EndsWith("\n\nLine\n");
        await Assert.That(pages[1].RelativePath.Value).IsEqualTo("entries/escaped/true/escaped/false.md");
    }

    /// <summary>Rejects an unfinished route placeholder instead of making a partial page.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Map_UnclosedPlaceholder_RejectsTemplate()
    {
        var mapping = ContentMapping.ForRoute("entries/{id"u8);
        await Assert.That(() => JsonContentMapper.Map([.. "[]"u8], mapping, "test"u8, NullLogger.Instance))
            .Throws<ContentLoaderException>();
    }

    /// <summary>Malformed JSON in the collection array throws a <see cref="ContentLoaderException"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MalformedJsonThrows()
    {
        var mapping = ContentMapping.ForRoute(SlugRoute);
        var json = "[ this is not json"u8.ToArray();
        await Assert.That(() => _ = JsonContentMapper.Map(json, mapping, "test"u8, NullLogger.Instance))
            .Throws<ContentLoaderException>();
    }

    /// <summary>An empty or missing route template is rejected when the mapping is validated.</summary>
    /// <param name="missing">Whether no route array was supplied.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EmptyRouteTemplateRejected(bool missing)
    {
        var mapping = new ContentMapping(missing ? null! : [], [], [], []);
        await Assert.That(mapping.Validate).Throws<ArgumentException>();
    }

    /// <summary>The fluent mutators compose without mutating the source mapping.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MappingMutatorsCompose()
    {
        var baseMapping = ContentMapping.ForRoute("p/{id}.md"u8);
        var derived = baseMapping.WithBodyKey("content"u8).WithCollectionPointer("a.b"u8);

        await Assert.That(Encoding.UTF8.GetString(derived.BodyKey)).IsEqualTo("content");
        await Assert.That(Encoding.UTF8.GetString(derived.CollectionPointer)).IsEqualTo("a.b");
        await Assert.That(baseMapping.BodyKey).IsEmpty();
    }

    /// <summary>Records the warnings produced by the mapper.</summary>
    private sealed class WarningLogger : ILogger
    {
        /// <summary>Gets the warning messages in the order they were logged.</summary>
        public List<string> Messages { get; } = [];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Warning;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
