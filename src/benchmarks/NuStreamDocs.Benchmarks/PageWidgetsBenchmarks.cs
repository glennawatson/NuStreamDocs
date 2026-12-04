// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Announcement;
using NuStreamDocs.Comments;
using NuStreamDocs.Common;
using NuStreamDocs.Feedback;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the page render cost of announcements, comments, and feedback widgets.</summary>
[DebuggerDisplay("PageWidgetsBenchmarks: ParagraphCount={ParagraphCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class PageWidgetsBenchmarks
{
    /// <summary>Accommodates the widget markup without growing the reusable output buffer.</summary>
    private const int WidgetOutputCapacity = 4096;

    /// <summary>Relative path of the benchmark page.</summary>
    private static readonly FilePath PagePath = new("guide/page.md");

    /// <summary>Announcement plugin with a dismissal ID and a site-wide notice.</summary>
    private readonly AnnouncementPlugin _announcement = new(new AnnouncementOptions(
        [.. "release-2"u8],
        [.. "**Release 2** is out. [Read the notes](/news/release-2/)."u8],
        true));

    /// <summary>Comments plugin with a category name that needs attribute escaping.</summary>
    private readonly CommentsPlugin _comments = new(CommentsOptions.Create("example/docs"u8, "repo-id"u8, "Docs & Guides"u8, "category-id"u8));

    /// <summary>Feedback plugin with no follow-up link.</summary>
    private readonly FeedbackPlugin _feedback = new();

    /// <summary>Feedback plugin with a follow-up link for negative answers.</summary>
    private readonly FeedbackPlugin _feedbackWithLink = new(FeedbackOptions.Default with
    {
        NotHelpfulLinkTemplate = [.. "https://feedback.example/?url={url}&title={title}"u8],
    });

    /// <summary>Output buffer shared across render invocations.</summary>
    private ArrayBufferWriter<byte> _sink = null!;

    /// <summary>The themed page with widget head fragments and no widgets in the body.</summary>
    private byte[] _html = [];

    /// <summary>Gets or sets the number of content paragraphs, including a minimal empty body.</summary>
    [Params(0, 128)]
    public int ParagraphCount { get; set; }

    /// <summary>Gets the source for a page with no frontmatter overrides.</summary>
    private static ReadOnlySpan<byte> DefaultSource => "# Getting started"u8;

    /// <summary>Builds the themed HTML fixture with all three plugins' head fragments.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var paragraph = "<p>Use the configuration example as a starting point for your project.</p>"u8;
        var html = new ArrayBufferWriter<byte>((paragraph.Length * ParagraphCount) + WidgetOutputCapacity);
        html.Write("<!DOCTYPE html><html><head><title>Getting started</title>"u8);
        _announcement.WriteHeadExtra(html);
        _comments.WriteHeadExtra(html);
        _feedback.WriteHeadExtra(html);
        html.Write("</head><body><main>"u8);
        for (var index = 0; index < ParagraphCount; index++)
        {
            html.Write(paragraph);
        }

        html.Write("</main></body></html>"u8);
        _html = html.WrittenSpan.ToArray();
        _sink = new(_html.Length + WidgetOutputCapacity);
    }

    /// <summary>Inserts the site-wide dismissible announcement on a page without an override.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int AnnouncementSiteWide() => Render(_announcement, DefaultSource);

    /// <summary>Renders a page announcement from Markdown in its frontmatter.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int AnnouncementOverride() => Render(
        _announcement,
        "---\nbanner: 'See the **new** [installation steps](/install/).'\n---\n# Getting started"u8);

    /// <summary>Removes the announcement stylesheet on a page that hides the site-wide announcement.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int AnnouncementHidden() => Render(_announcement, "---\nbanner: false\n---\n# Getting started"u8);

    /// <summary>Appends the giscus markup on a page with comments enabled.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int CommentsEnabled() => Render(_comments, "---\ncomments: true\n---\n# Getting started"u8);

    /// <summary>Copies the HTML without giscus markup when the page opts out.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int CommentsDisabled() => Render(_comments, "---\ncomments: false\n---\n# Getting started"u8);

    /// <summary>Appends the feedback widget without a follow-up link.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int FeedbackDefault() => Render(_feedback, DefaultSource);

    /// <summary>Appends the feedback widget with a follow-up URL that requires HTML attribute escaping.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int FeedbackWithLink() => Render(_feedbackWithLink, DefaultSource);

    /// <summary>Copies the HTML without appending the feedback widget when the page opts out.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int FeedbackHidden() => Render(_feedback, "---\nfeedback: false\n---\n# Getting started"u8);

    /// <summary>Runs a widget's post-render pass using the preallocated output buffer.</summary>
    /// <param name="plugin">Widget plugin under measurement.</param>
    /// <param name="source">Markdown source, including any frontmatter that controls the widget.</param>
    /// <returns>The number of UTF-8 bytes written.</returns>
    private int Render(IPagePostRenderPlugin plugin, ReadOnlySpan<byte> source)
    {
        _sink.ResetWrittenCount();
        var context = new PagePostRenderContext(PagePath, source, _html, _sink);
        plugin.PostRender(in context);
        return _sink.WrittenCount;
    }
}
