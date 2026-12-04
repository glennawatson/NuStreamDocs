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

        var insertAt = FindHeadingEnd(html);
        output.Write(html[..insertAt]);
        WriteBlock(output, minutes);
        output.Write(html[insertAt..]);
    }

    /// <summary>Finds the end of the first real H1, ignoring lookalikes in comments, attributes and raw text.</summary>
    /// <param name="html">Rendered HTML.</param>
    /// <returns>Position after the first H1, or zero when there is no complete H1.</returns>
    private static int FindHeadingEnd(ReadOnlySpan<byte> html)
    {
        var cursor = 0;
        var headingOpen = false;
        while (TryReadTag(html, ref cursor, out var tag))
        {
            var closing = tag.StartsWith("/"u8);
            var name = Utf8HtmlScanner.ReadTagName(closing ? tag[1..] : tag);
            if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "h1"u8))
            {
                if (closing && headingOpen)
                {
                    return cursor;
                }

                headingOpen = !closing;
                continue;
            }

            if (!closing && IsRawTextElement(name))
            {
                cursor += Utf8HtmlScanner.SkipRawText(html[cursor..], name);
            }
        }

        return 0;
    }

    /// <summary>Finds the next complete tag or comment.</summary>
    /// <param name="html">Rendered HTML.</param>
    /// <param name="cursor">Search position, updated past the tag on success.</param>
    /// <param name="tag">Contents between the tag's angle brackets.</param>
    /// <returns>True on a complete tag or comment.</returns>
    private static bool TryReadTag(ReadOnlySpan<byte> html, scoped ref int cursor, out ReadOnlySpan<byte> tag)
    {
        tag = default;
        var opening = html[cursor..].IndexOf((byte)'<');
        if (opening < 0)
        {
            return false;
        }

        var start = cursor + opening + 1;
        var tail = html[start..];
        var end = Utf8HtmlScanner.FindTagEnd(tail);
        if (end < 0)
        {
            return false;
        }

        cursor = start + end + 1;
        tag = tail[..end];
        return true;
    }

    /// <summary>Identifies elements whose contents are text, not page headings.</summary>
    /// <param name="name">Opening tag name.</param>
    /// <returns>True when the element contents are text.</returns>
    private static bool IsRawTextElement(ReadOnlySpan<byte> name) =>
        AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "script"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "style"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "textarea"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "title"u8);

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
