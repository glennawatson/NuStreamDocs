// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Csp;

/// <summary>Injects a per-page <c>&lt;meta http-equiv="Content-Security-Policy"&gt;</c> into the head, hashing each page's inline scripts (and, optionally, styles) into the policy.</summary>
[System.Diagnostics.DebuggerDisplay("CspPlugin: {Name}")]
public sealed class CspPlugin : IPagePostRenderPlugin
{
    /// <summary>Tiebreak putting this after the privacy plugin's external-asset rewrite, so the policy needn't allow rewritten-away origins.</summary>
    private const int PostRenderTiebreak = 100;

    /// <summary>Plugin options.</summary>
    private readonly CspOptions _options;

    /// <summary>Initializes a new instance of the <see cref="CspPlugin"/> class with default options.</summary>
    public CspPlugin()
        : this(CspOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CspPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public CspPlugin(in CspOptions options) => _options = options;

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "csp"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Latest, PostRenderTiebreak);

    /// <summary>Gets the closing-head marker; a page without one has no head to protect.</summary>
    private static ReadOnlySpan<byte> HeadClose => "</head>"u8;

    /// <summary>Gets the opening-head tag name, matched without its closing <c>&gt;</c> so attributes are allowed.</summary>
    private static ReadOnlySpan<byte> HeadOpen => "<head"u8;

    /// <summary>Gets the lowercase start of a character-set <c>&lt;meta&gt;</c>, which must stay the first element in the head.</summary>
    private static ReadOnlySpan<byte> MetaCharset => "<meta charset"u8;

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => _options.Enabled && html.IndexOf(HeadClose) >= 0;

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var html = context.Html;
        var headClose = html.IndexOf(HeadClose);
        if (!_options.Enabled || headClose < 0)
        {
            context.Output.Write(html);
            return;
        }

        // A meta policy only governs the elements after it, so it goes at the top of the head.
        var insertAt = FindInsertPoint(html, headClose);

        List<byte[]> scriptHashes = [];
        List<byte[]> styleHashes = [];
        if ((_options.HashInlineScripts || _options.HashInlineStyles) && CspInlineHasher.MayHaveInlineBlocks(html))
        {
            if (_options.HashInlineScripts)
            {
                CspInlineHasher.HashScripts(html, scriptHashes);
            }

            if (_options.HashInlineStyles)
            {
                CspInlineHasher.HashStyles(html, styleHashes);
            }
        }

        var csp = CspBuilder.BuildForMetaElement(scriptHashes, styleHashes, _options);
        context.Output.Write(html[..insertAt]);
        context.Output.Write("<meta http-equiv=\""u8);
        context.Output.Write(_options.Mode == CspMode.ReportOnly
            ? "Content-Security-Policy-Report-Only"u8
            : "Content-Security-Policy"u8);
        context.Output.Write("\" content=\""u8);
        WriteAttributeEscaped(context.Output, csp);
        context.Output.Write("\">\n"u8);
        context.Output.Write(html[insertAt..]);
    }

    /// <summary>Finds where the policy <c>&lt;meta&gt;</c> goes: after the opening head tag, and after a leading <c>&lt;meta charset&gt;</c>.</summary>
    /// <param name="html">Page HTML.</param>
    /// <param name="headClose">Offset of <c>&lt;/head&gt;</c>, used when no opening head tag is found.</param>
    /// <returns>The insertion offset.</returns>
    private static int FindInsertPoint(ReadOnlySpan<byte> html, int headClose)
    {
        var headOpen = FindHeadOpen(html[..headClose]);
        if (headOpen < 0)
        {
            return headClose;
        }

        var tagEnd = html[headOpen..headClose].IndexOf((byte)'>');
        if (tagEnd < 0)
        {
            return headClose;
        }

        var afterHead = headOpen + tagEnd + 1;
        var next = AsciiByteHelpers.SkipWhitespace(html, afterHead);
        if (next >= headClose || !AsciiByteHelpers.StartsWithIgnoreAsciiCase(html, next, MetaCharset))
        {
            return afterHead;
        }

        var charsetEnd = html[next..headClose].IndexOf((byte)'>');
        return charsetEnd < 0 ? afterHead : next + charsetEnd + 1;
    }

    /// <summary>Finds the opening <c>&lt;head&gt;</c> tag, skipping names that only start with <c>head</c> such as <c>&lt;header&gt;</c>.</summary>
    /// <param name="html">HTML before <c>&lt;/head&gt;</c>.</param>
    /// <returns>Offset of the tag's <c>&lt;</c>, or -1 when absent.</returns>
    private static int FindHeadOpen(ReadOnlySpan<byte> html)
    {
        var from = 0;
        while (from < html.Length)
        {
            var rel = html[from..].IndexOf(HeadOpen);
            if (rel < 0)
            {
                return -1;
            }

            var at = from + rel;
            var after = at + HeadOpen.Length;
            if (after < html.Length && (html[after] is (byte)'>' || AsciiByteHelpers.IsAsciiWhitespace(html[after])))
            {
                return at;
            }

            from = after;
        }

        return -1;
    }

    /// <summary>Writes <paramref name="value"/> into an HTML double-quoted attribute, escaping <c>&amp;</c> and <c>"</c>.</summary>
    /// <param name="sink">Destination.</param>
    /// <param name="value">UTF-8 bytes to write.</param>
    private static void WriteAttributeEscaped(IBufferWriter<byte> sink, byte[] value)
    {
        var start = 0;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] is not ((byte)'&' or (byte)'"'))
            {
                continue;
            }

            sink.Write(value.AsSpan(start, i - start));
            sink.Write(value[i] == (byte)'&' ? "&amp;"u8 : "&quot;"u8);
            start = i + 1;
        }

        sink.Write(value.AsSpan(start));
    }
}
