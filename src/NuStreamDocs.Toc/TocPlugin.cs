// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Toc.Logging;

namespace NuStreamDocs.Toc;

/// <summary>
/// Per-page table-of-contents and permalink-anchor plugin (mirrors mkdocs <c>toc</c>).
/// In post-render: scans headings, slugifies them, splices <c>id</c> attributes and
/// permalink anchors, and (when <see cref="TocOptions.MarkerSubstitute"/> is true)
/// replaces a <c>&lt;!--@@toc@@--&gt;</c> marker with the rendered TOC fragment.
/// </summary>
[System.Diagnostics.DebuggerDisplay("TocPlugin: {Name}")]
public sealed class TocPlugin : IPagePostRenderPlugin
{
    /// <summary>Tiebreak that orders TOC marker substitution after the theme shell wrap (which uses the bare <see cref="PluginBand.Latest"/>).</summary>
    private const int PostRenderTiebreak = 1;

    /// <summary>Configured option set.</summary>
    private readonly TocOptions _options;

    /// <summary>Logger for heading diagnostics.</summary>
    private readonly ILogger _logger;

    /// <summary>UTF-8 bytes of the configured permalink glyph.</summary>
    private readonly byte[] _permalinkSymbolBytes;

    /// <summary>Initializes a new instance of the <see cref="TocPlugin"/> class with default options.</summary>
    public TocPlugin()
        : this(TocOptions.Default, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TocPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public TocPlugin(in TocOptions options)
        : this(options, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TocPlugin"/> class with a logger.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="logger">Logger.</param>
    public TocPlugin(in TocOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
        _permalinkSymbolBytes = string.IsNullOrEmpty(options.PermalinkSymbol)
            ? []
            : Encoding.UTF8.GetBytes(options.PermalinkSymbol);
    }

    /// <summary>Gets the UTF-8 marker bytes the theme places where the rendered TOC should land.</summary>
    public static byte[] TocMarker { get; } = [.. "<!--@@toc@@-->"u8];

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "toc"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Latest, PostRenderTiebreak);

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => html.IndexOf("<h"u8) >= 0 || html.IndexOf("<H"u8) >= 0;

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var snapshot = context.Html;
        var output = context.Output;
        if (snapshot.IsEmpty)
        {
            return;
        }

        TocLoggingHelper.LogTocStart(_logger, context.RelativePath.Value);
        var started = Stopwatch.GetTimestamp();

        Heading[] headingBuffer = [];
        try
        {
            var headings = HeadingScanner.ScanRented(snapshot, ref headingBuffer);
            if (headings.IsEmpty)
            {
                Utf8StringWriter.Write(output, snapshot);
                var duration = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                TocLoggingHelper.LogTocComplete(_logger, context.RelativePath.Value, 0, 0, duration);
                return;
            }

            var collisions = HeadingSlugifier.AssignSlugsInPlace(snapshot, headings);
            if (_options.MarkerSubstitute)
            {
                using var rental = PageBuilderPool.Rent(snapshot.Length);
                var scratch = rental.Writer;
                HeadingRewriter.RewriteHeadings(snapshot, headings, _permalinkSymbolBytes, scratch);
                SubstituteMarker(scratch.WrittenSpan, snapshot, headings, output);
            }
            else
            {
                HeadingRewriter.RewriteHeadings(snapshot, headings, _permalinkSymbolBytes, output);
            }

            var elapsed = Stopwatch.GetElapsedTime(started);
            TocLoggingHelper.LogTocComplete(
                _logger,
                context.RelativePath.Value,
                headings.Length,
                collisions,
                (long)elapsed.TotalMilliseconds);
        }
        finally
        {
            HeadingScanner.ReturnRental(headingBuffer);
        }
    }

    /// <summary>Locates the TOC marker in the heading-rewritten body and either splices the fragment in or copies the body verbatim.</summary>
    /// <param name="rewritten">Heading-rewritten HTML produced for this page.</param>
    /// <param name="sourceSnapshot">Original pre-rewrite HTML snapshot used for heading-text slices.</param>
    /// <param name="headings">Slugged headings.</param>
    /// <param name="output">Final output sink.</param>
    private void SubstituteMarker(
        ReadOnlySpan<byte> rewritten,
        ReadOnlySpan<byte> sourceSnapshot,
        ReadOnlySpan<Heading> headings,
        IBufferWriter<byte> output)
    {
        var markerIndex = rewritten.IndexOf(TocMarker.AsSpan());
        if (markerIndex < 0)
        {
            Utf8StringWriter.Write(output, rewritten);
            return;
        }

        var prefix = rewritten[..markerIndex];
        var suffix = rewritten[(markerIndex + TocMarker.Length)..];

        TocFragmentRenderer.RenderBetween(sourceSnapshot, headings, in _options, prefix, suffix, output);
    }
}
