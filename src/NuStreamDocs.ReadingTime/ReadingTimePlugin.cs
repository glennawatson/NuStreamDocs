// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.ReadingTime;

/// <summary>
/// Adds an estimated reading time under each page's first heading. The frontmatter key <c>reading_time</c>
/// overrides the estimate with a number of minutes, and <c>reading_time: false</c> hides it on that page.
/// </summary>
[System.Diagnostics.DebuggerDisplay("ReadingTimePlugin: {Name}")]
public sealed class ReadingTimePlugin : IPagePostRenderPlugin
{
    /// <summary>Size of the stack buffer used to format the minute count.</summary>
    private const int MinuteBufferLength = 11;

    /// <summary>Length of the closing <c>&lt;/h1&gt;</c> tag.</summary>
    private const int HeadingCloseLength = 5;

    /// <summary>Configured options.</summary>
    private readonly ReadingTimeOptions _options;

    /// <summary>Initializes a new instance of the <see cref="ReadingTimePlugin"/> class with default options.</summary>
    public ReadingTimePlugin()
        : this(ReadingTimeOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ReadingTimePlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public ReadingTimePlugin(ReadingTimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "reading-time"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Normal);

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => !html.IsEmpty;

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var html = context.Html;
        var output = context.Output;
        if (!TryGetMinutes(context.Source, out var minutes))
        {
            output.Write(html);
            return;
        }

        var headingIndex = html.IndexOf("</h1>"u8);
        var insertAt = headingIndex < 0 ? 0 : headingIndex + HeadingCloseLength;
        output.Write(html[..insertAt]);
        WriteBlock(output, minutes);
        output.Write(html[insertAt..]);
    }

    /// <summary>Resolves the minutes to show for a page.</summary>
    /// <param name="source">UTF-8 Markdown source including frontmatter.</param>
    /// <param name="minutes">Minutes to display when the method returns true.</param>
    /// <returns>True when a reading time should be shown.</returns>
    private bool TryGetMinutes(ReadOnlySpan<byte> source, out int minutes)
    {
        minutes = 0;
        var value = FrontmatterValueExtractor.GetScalar(source, "reading_time"u8);
        if (value.SequenceEqual("false"u8))
        {
            return false;
        }

        if (Utf8Parser.TryParse(value, out int explicitMinutes, out var consumed) && consumed == value.Length && explicitMinutes > 0)
        {
            minutes = explicitMinutes;
            return true;
        }

        var wordsPerMinute = _options.WordsPerMinute < 1 ? ReadingTimeOptions.DefaultWordsPerMinute : _options.WordsPerMinute;
        var words = WordCounter.Count(source);
        minutes = Math.Max(1, (words + wordsPerMinute - 1) / wordsPerMinute);
        return true;
    }

    /// <summary>Writes the reading-time paragraph.</summary>
    /// <param name="output">UTF-8 sink.</param>
    /// <param name="minutes">Minutes to show.</param>
    private void WriteBlock(IBufferWriter<byte> output, int minutes)
    {
        Span<byte> digits = stackalloc byte[MinuteBufferLength];
        _ = Utf8Formatter.TryFormat(minutes, digits, out var written);
        var number = digits[..written];

        output.Write("<p class=\"nd-reading-time\"><time datetime=\"PT"u8);
        output.Write(number);
        output.Write("M\">"u8);
        output.Write(number);
        output.Write(" "u8);
        XmlEntityEscaper.WriteEscaped(output, _options.Label, XmlEntityEscaper.Mode.HtmlAttribute);
        output.Write("</time></p>"u8);
    }
}
