// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Html;

namespace NuStreamDocs.Csp;

/// <summary>Builds the <c>Content-Security-Policy</c> directive string for a page from its inline-block hashes and the configured options.</summary>
public static class CspBuilder
{
    /// <summary>Position of <c>frame-ancestors</c> in a header policy, after <c>object-src</c>, so the header output keeps its directive order.</summary>
    private const int FrameAncestorsPosition = 3;

    /// <summary>Directive names browsers ignore when the policy arrives in a <c>&lt;meta&gt;</c> element; they only work as a response header.</summary>
    private static readonly byte[][] HeaderOnlyDirectives =
    [
        [.. "frame-ancestors"u8],
        [.. "report-uri"u8],
        [.. "report-to"u8],
        [.. "sandbox"u8],
    ];

    /// <summary>The location where the policy is used.</summary>
    private enum PolicyTarget
    {
        /// <summary>A response header.</summary>
        Header = 0,

        /// <summary>The unescaped policy for an HTML meta element.</summary>
        Meta = 1,

        /// <summary>A quoted <c>content</c> attribute in HTML markup.</summary>
        MetaAttribute = 2,
    }

    /// <summary>Gets the self source bytes.</summary>
    private static ReadOnlySpan<byte> SelfSource => "'self'"u8;

    /// <summary>Builds the CSP value for one page, for a <c>Content-Security-Policy</c> response header.</summary>
    /// <param name="scriptHashes"><c>'sha256-…'</c> tokens for the page's inline scripts (used only when <see cref="CspOptions.HashInlineScripts"/> is true).</param>
    /// <param name="styleHashes"><c>'sha256-…'</c> tokens for the page's inline styles (used only when <see cref="CspOptions.HashInlineStyles"/> is true).</param>
    /// <param name="options">Plugin options.</param>
    /// <returns>The CSP value bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Build(
        IReadOnlyList<byte[]> scriptHashes,
        IReadOnlyList<byte[]> styleHashes,
        in CspOptions options) =>
        Build(scriptHashes, styleHashes, options, PolicyTarget.Header);

    /// <summary>Builds the CSP value for one page's <c>&lt;meta http-equiv&gt;</c> element, leaving out the directives that only work as a response header.</summary>
    /// <param name="scriptHashes"><c>'sha256-…'</c> tokens for the page's inline scripts (used only when <see cref="CspOptions.HashInlineScripts"/> is true).</param>
    /// <param name="styleHashes"><c>'sha256-…'</c> tokens for the page's inline styles (used only when <see cref="CspOptions.HashInlineStyles"/> is true).</param>
    /// <param name="options">Plugin options.</param>
    /// <returns>The CSP value bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] BuildForMetaElement(
        IReadOnlyList<byte[]> scriptHashes,
        IReadOnlyList<byte[]> styleHashes,
        in CspOptions options) =>
        Build(scriptHashes, styleHashes, options, PolicyTarget.Meta);

    /// <summary>Writes the page's meta policy as the value of a double-quoted HTML attribute.</summary>
    /// <param name="scriptHashes">The page's inline script source tokens.</param>
    /// <param name="styleHashes">The page's inline style source tokens.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="sink">Destination for the escaped attribute value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteMetaAttribute(
        IReadOnlyList<byte[]> scriptHashes,
        IReadOnlyList<byte[]> styleHashes,
        in CspOptions options,
        IBufferWriter<byte> sink) =>
        WritePolicy(scriptHashes, styleHashes, options, PolicyTarget.MetaAttribute, sink);

    /// <summary>Builds the CSP value for one page.</summary>
    /// <param name="scriptHashes">Hash tokens for the page's inline scripts.</param>
    /// <param name="styleHashes">Hash tokens for the page's inline styles.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="target">Controls which directives to include.</param>
    /// <returns>The CSP value bytes.</returns>
    private static byte[] Build(
        IReadOnlyList<byte[]> scriptHashes,
        IReadOnlyList<byte[]> styleHashes,
        in CspOptions options,
        PolicyTarget target)
    {
        ArrayBufferWriter<byte> sink = new();
        WritePolicy(scriptHashes, styleHashes, options, target, sink);
        return sink.WrittenSpan.ToArray();
    }

    /// <summary>Writes the configured directives and inline-block source tokens in policy order.</summary>
    /// <param name="scriptHashes">Hash tokens for the page's inline scripts.</param>
    /// <param name="styleHashes">Hash tokens for the page's inline styles.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="target">The policy destination.</param>
    /// <param name="sink">Destination for the policy bytes.</param>
    private static void WritePolicy(
        IReadOnlyList<byte[]> scriptHashes,
        IReadOnlyList<byte[]> styleHashes,
        in CspOptions options,
        PolicyTarget target,
        IBufferWriter<byte> sink)
    {
        var directives = CreateDirectives(scriptHashes, styleHashes, options, target is not PolicyTarget.Header);
        var escapeAttribute = target is PolicyTarget.MetaAttribute;
        var first = true;
        for (var i = 0; i < directives.Count; i++)
        {
            WriteSeparator(sink, ref first);
            WriteValue(sink, directives[i].Name, escapeAttribute);
            for (var s = 0; s < directives[i].Sources.Count; s++)
            {
                sink.Write(" "u8);
                WriteValue(sink, directives[i].Sources[s], escapeAttribute);
            }
        }

        WriteTrailingDirectives(sink, ref first, options, target);
    }

    /// <summary>Creates the source-list directives, with the configured extra sources merged in.</summary>
    /// <param name="scriptHashes">Hash tokens for the page's inline scripts.</param>
    /// <param name="styleHashes">Hash tokens for the page's inline styles.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="metaElement">True to leave out the header-only directives.</param>
    /// <returns>The directives in output order.</returns>
    private static List<Directive> CreateDirectives(
        IReadOnlyList<byte[]> scriptHashes,
        IReadOnlyList<byte[]> styleHashes,
        in CspOptions options,
        bool metaElement)
    {
        var directives = new List<Directive>
        {
            new([.. "default-src"u8], [options.DefaultSrc]),
            new([.. "base-uri"u8], [options.BaseUri]),
            new([.. "object-src"u8], [[.. "'none'"u8]]),
            new([.. "img-src"u8], [[.. SelfSource], [.. "data:"u8]]),
            new([.. "font-src"u8], [[.. SelfSource]]),
            new([.. "style-src"u8], InlineSourceList(options.HashInlineStyles, styleHashes)),
            new([.. "script-src"u8], InlineSourceList(options.HashInlineScripts, scriptHashes)),
        };

        if (!metaElement)
        {
            directives.Insert(FrameAncestorsPosition, new([.. "frame-ancestors"u8], [options.FrameAncestors]));
        }

        for (var i = 0; i < options.ExtraSources.Length; i++)
        {
            if (metaElement && IsHeaderOnly(options.ExtraSources[i].Directive))
            {
                continue;
            }

            FindOrAdd(directives, options.ExtraSources[i].Directive).Sources.Add(options.ExtraSources[i].Source);
        }

        return directives;
    }

    /// <summary>Writes the verbatim extra directives, <c>upgrade-insecure-requests</c> and <c>report-uri</c>.</summary>
    /// <param name="sink">Destination.</param>
    /// <param name="first">Tracks whether the next write is the first directive.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="target">The policy destination.</param>
    private static void WriteTrailingDirectives(IBufferWriter<byte> sink, ref bool first, in CspOptions options, PolicyTarget target)
    {
        var metaElement = target is not PolicyTarget.Header;
        for (var i = 0; i < options.ExtraDirectives.Length; i++)
        {
            if (metaElement && IsHeaderOnly(options.ExtraDirectives[i]))
            {
                continue;
            }

            WriteSeparator(sink, ref first);
            WriteValue(sink, options.ExtraDirectives[i], target is PolicyTarget.MetaAttribute);
        }

        if (options.UpgradeInsecureRequests)
        {
            WriteSeparator(sink, ref first);
            sink.Write("upgrade-insecure-requests"u8);
        }

        var reportUri = options.ReportUri.AsSpan();
        if (metaElement || reportUri is [])
        {
            return;
        }

        WriteSeparator(sink, ref first);
        sink.Write("report-uri "u8);
        sink.Write(reportUri);
    }

    /// <summary>True when <paramref name="directive"/> (a name, or a full directive starting with its name) only works as a response header.</summary>
    /// <param name="directive">UTF-8 directive name or directive text.</param>
    /// <returns>True for <c>frame-ancestors</c>, <c>report-uri</c>, <c>report-to</c> and <c>sandbox</c>.</returns>
    private static bool IsHeaderOnly(ReadOnlySpan<byte> directive)
    {
        var trimmed = directive.TrimStart(" "u8);
        var nameEnd = trimmed.IndexOf((byte)' ');
        var name = nameEnd < 0 ? trimmed : trimmed[..nameEnd];
        for (var i = 0; i < HeaderOnlyDirectives.Length; i++)
        {
            if (name.SequenceEqual(HeaderOnlyDirectives[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns <c>['self', …hashes]</c> when hashing is on, otherwise <c>['self', 'unsafe-inline']</c>.</summary>
    /// <param name="hash">Whether hashing is enabled for this directive.</param>
    /// <param name="hashes">The page's hash tokens.</param>
    /// <returns>The source list.</returns>
    private static List<byte[]> InlineSourceList(bool hash, IReadOnlyList<byte[]> hashes)
    {
        List<byte[]> sources = [[.. SelfSource]];
        if (!hash)
        {
            sources.Add([.. "'unsafe-inline'"u8]);
            return sources;
        }

        for (var i = 0; i < hashes.Count; i++)
        {
            sources.Add(hashes[i]);
        }

        return sources;
    }

    /// <summary>Finds the directive named <paramref name="name"/> in <paramref name="directives"/>, adding an empty one when absent.</summary>
    /// <param name="directives">The directive list.</param>
    /// <param name="name">UTF-8 directive name.</param>
    /// <returns>The matching (or newly added) directive.</returns>
    private static Directive FindOrAdd(List<Directive> directives, byte[] name)
    {
        for (var i = 0; i < directives.Count; i++)
        {
            if (directives[i].Name.AsSpan().SequenceEqual(name))
            {
                return directives[i];
            }
        }

        Directive added = new(name, []);
        directives.Add(added);
        return added;
    }

    /// <summary>Writes one policy fragment in the destination's encoding.</summary>
    /// <param name="sink">Destination for the fragment.</param>
    /// <param name="value">The policy fragment.</param>
    /// <param name="escapeAttribute">Whether the fragment is part of an HTML attribute.</param>
    private static void WriteValue(IBufferWriter<byte> sink, ReadOnlySpan<byte> value, bool escapeAttribute)
    {
        if (escapeAttribute)
        {
            HtmlEscape.EscapeAttribute(value, sink);
            return;
        }

        sink.Write(value);
    }

    /// <summary>Writes <c>"; "</c> before every directive except the first.</summary>
    /// <param name="sink">Destination.</param>
    /// <param name="first">Tracks whether the next write is the first directive.</param>
    private static void WriteSeparator(IBufferWriter<byte> sink, ref bool first)
    {
        if (!first)
        {
            sink.Write("; "u8);
        }

        first = false;
    }

    /// <summary>One CSP directive being assembled.</summary>
    /// <param name="Name">Directive name.</param>
    /// <param name="Sources">Allowed sources for the directive.</param>
    private sealed record Directive(byte[] Name, List<byte[]> Sources);
}
