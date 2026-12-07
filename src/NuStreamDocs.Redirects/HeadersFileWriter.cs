// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Redirects;

/// <summary>Formats <see cref="HeaderRule"/>s into the Netlify / Cloudflare-Pages <c>_headers</c> file, and supplies the default cache rules.</summary>
public static class HeadersFileWriter
{
    /// <summary>Number of default asset directories, including the content-hashed fonts directory.</summary>
    internal const int DefaultRuleCount = 7;

    /// <summary>Gets the scripts pattern.</summary>
    private static ReadOnlySpan<byte> Scripts => "/assets/javascripts/*"u8;

    /// <summary>Gets the stylesheets pattern.</summary>
    private static ReadOnlySpan<byte> Styles => "/assets/stylesheets/*"u8;

    /// <summary>Gets the images pattern.</summary>
    private static ReadOnlySpan<byte> Images => "/assets/images/*"u8;

    /// <summary>Gets the extra assets pattern.</summary>
    private static ReadOnlySpan<byte> Extra => "/assets/extra/*"u8;

    /// <summary>Gets the extensions pattern.</summary>
    private static ReadOnlySpan<byte> Extensions => "/assets/extensions/*"u8;

    /// <summary>Gets the external assets pattern.</summary>
    private static ReadOnlySpan<byte> External => "/assets/external/*"u8;

    /// <summary>Gets the content-hashed fonts pattern.</summary>
    private static ReadOnlySpan<byte> FontsPattern => "/assets/fonts/*"u8;

    /// <summary>Gets the one-week cache header without file indentation or line endings.</summary>
    private static ReadOnlySpan<byte> WeeklyHeader => "Cache-Control: public, max-age=604800"u8;

    /// <summary>Gets the font cache header without file indentation or line endings.</summary>
    private static ReadOnlySpan<byte> FontsHeader => "Cache-Control: public, max-age=31536000, immutable"u8;

    /// <summary>
    /// Returns the default cache rules: a one-week cache for the generated asset directories under <c>/assets/</c>, and an
    /// immutable cache for the content-hashed <c>/assets/fonts/*</c>.
    /// </summary>
    /// <returns>The default rule blocks, in emit order.</returns>
    /// <remarks>
    /// The patterns never overlap: Netlify and Cloudflare Pages apply every matching rule and comma-join repeated headers,
    /// so a broad <c>/assets/*</c> rule would give font files two conflicting <c>Cache-Control</c> values.
    /// </remarks>
    public static HeaderRule[] DefaultRules() =>
    [
        new([.. Scripts], [[.. WeeklyHeader]]),
        new([.. Styles], [[.. WeeklyHeader]]),
        new([.. Images], [[.. WeeklyHeader]]),
        new([.. Extra], [[.. WeeklyHeader]]),
        new([.. Extensions], [[.. WeeklyHeader]]),
        new([.. External], [[.. WeeklyHeader]]),
        new([.. FontsPattern], [[.. FontsHeader]])
    ];

    /// <summary>Writes the <c>_headers</c> file content for <paramref name="rules"/> (each block: pattern line, then two-space-indented header lines, then a blank line).</summary>
    /// <param name="rules">Rule blocks, in emit order.</param>
    /// <param name="writer">Destination.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteHeadersFile(IReadOnlyList<HeaderRule> rules, IBufferWriter<byte> writer) =>
        WriteHeadersFile(rules, writer, false);

    /// <summary>Writes author rules, optionally prepending the built-in blocks.</summary>
    /// <param name="rules">Author rules in their configured order.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="includeDefaults">Whether to prepend the built-in rules.</param>
    internal static void WriteHeadersFile(IReadOnlyList<HeaderRule> rules, IBufferWriter<byte> writer, bool includeDefaults)
    {
        if (includeDefaults)
        {
            WriteBlock(writer, Scripts, WeeklyHeader);
            WriteBlock(writer, Styles, WeeklyHeader);
            WriteBlock(writer, Images, WeeklyHeader);
            WriteBlock(writer, Extra, WeeklyHeader);
            WriteBlock(writer, Extensions, WeeklyHeader);
            WriteBlock(writer, External, WeeklyHeader);
            WriteBlock(writer, FontsPattern, FontsHeader);
        }

        for (var r = 0; r < rules.Count; r++)
        {
            writer.Write(rules[r].PathPattern);
            writer.Write("\n"u8);
            var lines = rules[r].HeaderLines;
            for (var i = 0; i < lines.Length; i++)
            {
                writer.Write("  "u8);
                writer.Write(lines[i]);
                writer.Write("\n"u8);
            }

            writer.Write("\n"u8);
        }
    }

    /// <summary>Writes a complete built-in block without constructing an editable rule.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="path">Path pattern.</param>
    /// <param name="header">Cache policy line.</param>
    private static void WriteBlock(IBufferWriter<byte> writer, ReadOnlySpan<byte> path, ReadOnlySpan<byte> header)
    {
        var headerStart = path.Length + "\n  "u8.Length;
        var headerEnd = headerStart + header.Length;
        var length = headerEnd + "\n\n"u8.Length;
        var output = writer.GetSpan(length);
        path.CopyTo(output);
        "\n  "u8.CopyTo(output[path.Length..]);
        header.CopyTo(output[headerStart..]);
        "\n\n"u8.CopyTo(output[headerEnd..]);
        writer.Advance(length);
    }
}
