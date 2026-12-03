// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes a <c>verdict</c> block: a review's title, star rating, summary, and pros and cons.</summary>
internal static class VerdictWriter
{
    /// <summary>Scale used when the rating names none, as in <c>rating: 4</c>.</summary>
    private const int DefaultScale = 5;

    /// <summary>Largest scale drawn as stars.</summary>
    private const int MaxScale = 10;

    /// <summary>Part of a star at or above which it is drawn full.</summary>
    private const double FullStarFill = 0.75;

    /// <summary>Part of a star at or above which it is drawn half full.</summary>
    private const double HalfStarFill = 0.25;

    /// <summary>Writes the verdict, or nothing when it has no rating, summary, pros or cons.</summary>
    /// <param name="block">The block; its argument is the title.</param>
    /// <param name="attributes">Extra attributes for the outer element.</param>
    /// <param name="writer">Destination.</param>
    internal static void Write(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        var options = block.Options;
        var hasRating = TryParseRating(ComponentOptionReader.GetValue(options, "rating"u8), out var score, out var scale, out var scoreText, out var scaleText);
        var pros = ComponentOptionReader.GetList(options, "pros"u8);
        var cons = ComponentOptionReader.GetList(options, "cons"u8);
        var body = AsciiByteHelpers.TrimAsciiWhitespace(block.Body);
        if (!hasRating && body is [] && pros is [] && cons is [])
        {
            return;
        }

        writer.Write("<section"u8);
        ComponentAttributeWriter.Write(writer, "nd-verdict"u8, attributes);
        writer.Write("><div class=\"nd-verdict__head\">"u8);
        if (block.Argument is [_, ..])
        {
            writer.Write("<p class=\"nd-verdict__title\">"u8);
            ComponentInlineWriter.Write(writer, block.Argument);
            writer.Write("</p>"u8);
        }

        if (hasRating)
        {
            WriteRating(writer, score, scale, scoreText, scaleText);
        }

        writer.Write("</div>\n\n"u8);
        if (body is [_, ..])
        {
            ComponentRewriter.Rewrite(body, writer);
            writer.Write("\n\n"u8);
        }

        if (pros is [_, ..] || cons is [_, ..])
        {
            writer.Write("<div class=\"nd-verdict__lists\">"u8);
            WriteList(writer, pros, "nd-verdict__pros"u8, LabelOrDefault(options, "pros-title"u8, "Pros"u8));
            WriteList(writer, cons, "nd-verdict__cons"u8, LabelOrDefault(options, "cons-title"u8, "Cons"u8));
            writer.Write("</div>"u8);
        }

        writer.Write("</section>\n\n"u8);
    }

    /// <summary>Reads <c>4.5/5</c>, <c>8/10</c> or <c>4</c>; the scale defaults to five and the score is clamped to it.</summary>
    /// <param name="value">Option value.</param>
    /// <param name="score">The score.</param>
    /// <param name="scale">The scale.</param>
    /// <param name="scoreText">The score as written.</param>
    /// <param name="scaleText">The scale as written, or empty for the default.</param>
    /// <returns>True when the value is a valid rating.</returns>
    internal static bool TryParseRating(
        ReadOnlySpan<byte> value,
        out double score,
        out int scale,
        out ReadOnlySpan<byte> scoreText,
        out ReadOnlySpan<byte> scaleText)
    {
        var slash = value.IndexOf((byte)'/');
        scoreText = AsciiByteHelpers.TrimAsciiWhitespace(slash < 0 ? value : value[..slash]);
        scaleText = slash < 0 ? default : AsciiByteHelpers.TrimAsciiWhitespace(value[(slash + 1)..]);
        if (!TryParseScale(scaleText, out scale)
            || !Utf8Parser.TryParse(scoreText, out score, out var used)
            || used != scoreText.Length
            || score < 0)
        {
            score = 0;
            return false;
        }

        score = Math.Min(score, scale);
        return true;
    }

    /// <summary>Reads the scale, or returns the default scale when none is written.</summary>
    /// <param name="scaleText">The scale as written, or empty.</param>
    /// <param name="scale">The scale.</param>
    /// <returns>True when the scale is empty or a whole number from 1 to <see cref="MaxScale"/>.</returns>
    private static bool TryParseScale(ReadOnlySpan<byte> scaleText, out int scale)
    {
        if (scaleText is [])
        {
            scale = DefaultScale;
            return true;
        }

        return Utf8Parser.TryParse(scaleText, out scale, out var used) && used == scaleText.Length && scale is >= 1 and <= MaxScale;
    }

    /// <summary>Returns the markup for one star filled by <paramref name="fill"/>.</summary>
    /// <param name="fill">How much of this star the score covers; may be below zero or above one.</param>
    /// <returns>The star element.</returns>
    private static ReadOnlySpan<byte> StarTag(double fill)
    {
        if (fill >= FullStarFill)
        {
            return "<span class=\"nd-star nd-star--full\"></span>"u8;
        }

        return fill >= HalfStarFill ? "<span class=\"nd-star nd-star--half\"></span>"u8 : "<span class=\"nd-star\"></span>"u8;
    }

    /// <summary>Writes the stars and the score, with an accessible label such as "Rated 4.5 out of 5".</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="score">The score.</param>
    /// <param name="scale">The scale.</param>
    /// <param name="scoreText">The score as written.</param>
    /// <param name="scaleText">The scale as written, or empty for the default.</param>
    private static void WriteRating(IBufferWriter<byte> writer, double score, int scale, ReadOnlySpan<byte> scoreText, ReadOnlySpan<byte> scaleText)
    {
        writer.Write("<p class=\"nd-verdict__rating\" role=\"img\" aria-label=\"Rated "u8);
        XmlEntityEscaper.WriteEscaped(writer, scoreText, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write(" out of "u8);
        WriteScale(writer, scale, scaleText);
        writer.Write("\"><span class=\"nd-verdict__stars\" aria-hidden=\"true\">"u8);
        for (var i = 0; i < scale; i++)
        {
            writer.Write(StarTag(score - i));
        }

        writer.Write("</span><span class=\"nd-verdict__score\" aria-hidden=\"true\"><b>"u8);
        XmlEntityEscaper.WriteEscaped(writer, scoreText, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("</b>/"u8);
        WriteScale(writer, scale, scaleText);
        writer.Write("</span></p>"u8);
    }

    /// <summary>Writes the scale as written, or the default scale.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="scale">The scale.</param>
    /// <param name="scaleText">The scale as written, or empty.</param>
    private static void WriteScale(IBufferWriter<byte> writer, int scale, ReadOnlySpan<byte> scaleText)
    {
        if (scaleText is [_, ..])
        {
            writer.Write(scaleText);
            return;
        }

        Span<byte> digits = stackalloc byte[2];
        _ = Utf8Formatter.TryFormat(scale, digits, out var written);
        writer.Write(digits[..written]);
    }

    /// <summary>Writes a titled pros or cons list; writes nothing when the list is empty.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="lines">Lines holding <c>- item</c> entries.</param>
    /// <param name="className">Class of the list's wrapper.</param>
    /// <param name="title">Heading text.</param>
    private static void WriteList(IBufferWriter<byte> writer, ReadOnlySpan<byte> lines, ReadOnlySpan<byte> className, ReadOnlySpan<byte> title)
    {
        if (lines is [])
        {
            return;
        }

        writer.Write("<div class=\""u8);
        writer.Write(className);
        writer.Write("\"><p class=\"nd-verdict__list-title\">"u8);
        ComponentInlineWriter.Write(writer, title);
        writer.Write("</p><ul>"u8);
        var cursor = 0;
        while (MarkdownListItemReader.TryReadNext(lines, ref cursor, out var item))
        {
            writer.Write("<li>"u8);
            ComponentInlineWriter.Write(writer, item);
            writer.Write("</li>"u8);
        }

        writer.Write("</ul></div>"u8);
    }

    /// <summary>Returns the option's value, or <paramref name="fallback"/> when it is not set.</summary>
    /// <param name="options">Option lines.</param>
    /// <param name="key">Option name.</param>
    /// <param name="fallback">Default text.</param>
    /// <returns>The label.</returns>
    private static ReadOnlySpan<byte> LabelOrDefault(ReadOnlySpan<byte> options, ReadOnlySpan<byte> key, ReadOnlySpan<byte> fallback)
    {
        var value = ComponentOptionReader.GetValue(options, key);
        return value is [_, ..] ? value : fallback;
    }
}
