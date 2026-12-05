// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Audit;

/// <summary>Runs every enabled accessibility and performance lint over a single rendered page.</summary>
public static class PageAuditor
{
    /// <summary>Audits one page's HTML.</summary>
    /// <param name="page">Site-relative URL of the page (used only to label the findings).</param>
    /// <param name="html">UTF-8 page HTML.</param>
    /// <param name="options">Audit options (rule toggles).</param>
    /// <returns>The findings, in lint order; empty when the page is a meta-refresh redirect stub or nothing fired.</returns>
    public static AuditDiagnostic[] Audit(UrlPath page, ReadOnlySpan<byte> html, AuditOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        HtmlTagCursor cursor = new(html);
        if (!cursor.MoveNext() || IsRefresh(cursor))
        {
            return [];
        }

        AuditFindings findings = default;
        try
        {
            return AuditPage(page, html, options, cursor, ref findings);
        }
        finally
        {
            findings.Dispose();
        }
    }

    /// <summary>Scans structural tags together and returns findings in lint order.</summary>
    /// <param name="page">Site-relative URL of the page.</param>
    /// <param name="html">The rendered page HTML.</param>
    /// <param name="options">Enabled rules.</param>
    /// <param name="cursor">Cursor positioned on the page's first tag.</param>
    /// <param name="findings">Temporary finding storage.</param>
    /// <returns>The findings, or an empty array for a redirect.</returns>
    private static AuditDiagnostic[] AuditPage(UrlPath page, ReadOnlySpan<byte> html, AuditOptions options, HtmlTagCursor cursor, ref AuditFindings findings)
    {
        DocumentStructureAudit.DocScanState document = default;
        var checkAlt = options.IsRuleEnabled(AuditRule.ImageMissingAlt);
        var checkDimensions = options.IsRuleEnabled(AuditRule.ImageMissingDimensions);
        var checkScripts = options.IsRuleEnabled(AuditRule.RenderBlockingScript);
        var checkHeadScripts = false;
        var blockingScripts = 0;
        do
        {
            var name = cursor.Name;
            if (cursor.IsEndTag)
            {
                if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "head"u8))
                {
                    checkHeadScripts = false;
                }

                continue;
            }

            DocumentStructureAudit.ApplyTag(ref document, cursor);
            if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "img"u8))
            {
                ImageAudit.CheckImage(cursor.Attributes, page, checkAlt, checkDimensions, ref findings);
            }
            else if (IsRefresh(cursor))
            {
                return [];
            }
            else if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "head"u8))
            {
                checkHeadScripts = checkScripts;
            }
            else if (checkHeadScripts && ScriptAudit.IsBlocking(cursor))
            {
                blockingScripts++;
            }
        }
        while (cursor.MoveNext());

        DocumentStructureAudit.Check(document, page, options, ref findings);
        InteractiveAudit.Check(html, page, options, ref findings);
        ScriptAudit.AddFindings(page, blockingScripts, ref findings);
        return findings.ToArray();
    }

    /// <summary>Checks a real meta element rather than text that resembles a refresh declaration.</summary>
    /// <param name="cursor">Cursor positioned on a start tag.</param>
    /// <returns>Whether the meta element declares a refresh.</returns>
    private static bool IsRefresh(HtmlTagCursor cursor) =>
        !cursor.IsEndTag && AsciiByteHelpers.EqualsIgnoreAsciiCase(cursor.Name, "meta"u8)
        && cursor.TryGetAttribute("http-equiv"u8, out var value)
        && AsciiByteHelpers.EqualsIgnoreAsciiCase(value, "refresh"u8);
}
