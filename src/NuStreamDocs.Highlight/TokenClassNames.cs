// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Highlight;

/// <summary>Short-form CSS class names for each <see cref="TokenClass"/> (compatible with mkdocs-material stylesheets).</summary>
public static class TokenClassNames
{
    /// <summary>Returns the CSS class for <paramref name="cls"/> as UTF-8 bytes.</summary>
    /// <param name="cls">Token classification.</param>
    /// <returns>UTF-8 class name (no quotes), or empty for plain text.</returns>
    public static ReadOnlySpan<byte> Css(TokenClass cls)
    {
        var tag = OpeningTag(cls);
        return tag.IsEmpty ? [] : tag["<span class=\""u8.Length..^"\">"u8.Length];
    }

    /// <summary>Returns the complete opening tag, or an empty span for unclassified text.</summary>
    /// <param name="cls">Token classification.</param>
    /// <returns>UTF-8 HTML ready to write to the output.</returns>
    internal static ReadOnlySpan<byte> OpeningTag(TokenClass cls) => cls switch
    {
        TokenClass.Whitespace => "<span class=\"w\">"u8,
        TokenClass.Name => "<span class=\"n\">"u8,
        TokenClass.NameFunction => "<span class=\"nf\">"u8,
        TokenClass.NameClass => "<span class=\"nc\">"u8,
        TokenClass.NameBuiltin => "<span class=\"nb\">"u8,
        TokenClass.NameAttribute => "<span class=\"na\">"u8,
        TokenClass.Keyword => "<span class=\"k\">"u8,
        TokenClass.KeywordConstant => "<span class=\"kc\">"u8,
        TokenClass.KeywordDeclaration => "<span class=\"kd\">"u8,
        TokenClass.KeywordType => "<span class=\"kt\">"u8,
        TokenClass.Operator => "<span class=\"o\">"u8,
        TokenClass.Punctuation => "<span class=\"p\">"u8,
        TokenClass.String => "<span class=\"s\">"u8,
        TokenClass.StringSingle => "<span class=\"s1\">"u8,
        TokenClass.StringDouble => "<span class=\"s2\">"u8,
        TokenClass.StringEscape => "<span class=\"se\">"u8,
        TokenClass.NumberInteger => "<span class=\"mi\">"u8,
        TokenClass.NumberFloat => "<span class=\"mf\">"u8,
        TokenClass.NumberHex => "<span class=\"mh\">"u8,
        TokenClass.CommentSingle => "<span class=\"c1\">"u8,
        TokenClass.CommentMulti => "<span class=\"cm\">"u8,
        TokenClass.CommentSpecial => "<span class=\"cs\">"u8,
        TokenClass.CommentPreproc => "<span class=\"cp\">"u8,
        TokenClass.DiffAddedLine => "<span class=\"gi\">"u8,
        TokenClass.DiffRemovedLine => "<span class=\"gd\">"u8,
        TokenClass.DiffFileHeader => "<span class=\"gh\">"u8,
        TokenClass.DiffHunkHeader => "<span class=\"gu\">"u8,
        _ => [],
    };
}
