// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Audit;

/// <summary>Performance lint flagging render-blocking <c>&lt;script src&gt;</c> elements inside <c>&lt;head&gt;</c>.</summary>
internal static class ScriptAudit
{
    /// <summary>Diagnostic message for a render-blocking head script.</summary>
    private const string RenderBlockingMessage =
        "<script src> in <head> is render-blocking. Add async, defer, or type=\"module\", or move it before </body>.";

    /// <summary>Tests whether a start tag in the head loads a blocking script.</summary>
    /// <param name="cursor">The current start tag.</param>
    /// <returns>True for an external script without deferred loading.</returns>
    internal static bool IsBlocking(HtmlTagCursor cursor) =>
        AsciiByteHelpers.EqualsIgnoreAsciiCase(cursor.Name, "script"u8)
        && cursor.HasAttribute("src"u8) && !IsDeferredLoad(cursor.Attributes);

    /// <summary>Appends script findings after the other lint groups.</summary>
    /// <param name="page">Site-relative URL of the page.</param>
    /// <param name="count">Number of blocking scripts in the head.</param>
    /// <param name="sink">Receives the findings.</param>
    internal static void AddFindings(UrlPath page, int count, ref AuditFindings sink)
    {
        for (var i = 0; i < count; i++)
        {
            sink.Add(new(page, AuditRule.RenderBlockingScript, RenderBlockingMessage));
        }
    }

    /// <summary>True when the script declares <c>async</c>, <c>defer</c>, or <c>type="module"</c> (which is deferred by default).</summary>
    /// <param name="attributes">Attribute text from the <c>&lt;script&gt;</c> tag.</param>
    /// <returns><see langword="true"/> when the script does not block first paint.</returns>
    private static bool IsDeferredLoad(ReadOnlySpan<byte> attributes)
    {
        if (HtmlAttr.Has(attributes, "async"u8) || HtmlAttr.Has(attributes, "defer"u8))
        {
            return true;
        }

        return HtmlAttr.TryGet(attributes, "type"u8, out var type)
               && AsciiByteHelpers.EqualsIgnoreAsciiCase(AsciiByteHelpers.TrimAsciiWhitespace(type), "module"u8);
    }
}
