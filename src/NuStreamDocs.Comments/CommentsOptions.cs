// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Comments;

/// <summary>Configuration for <see cref="CommentsPlugin"/>. The first eleven values mirror giscus' <c>data-*</c> attributes.</summary>
/// <param name="Repo">UTF-8 <c>owner/name</c> of the GitHub repository that holds the discussions.</param>
/// <param name="RepoId">UTF-8 repository ID from the giscus setup page.</param>
/// <param name="Category">UTF-8 name of the discussion category.</param>
/// <param name="CategoryId">UTF-8 discussion category ID from the giscus setup page.</param>
/// <param name="Mapping">UTF-8 rule that maps a page to a discussion, such as <c>pathname</c>, <c>url</c>, <c>title</c> or <c>og:title</c>.</param>
/// <param name="Strict">When true, giscus matches the discussion title exactly.</param>
/// <param name="ReactionsEnabled">When true, giscus shows reactions on the main post.</param>
/// <param name="InputPosition">UTF-8 position of the comment box, <c>top</c> or <c>bottom</c>.</param>
/// <param name="Language">UTF-8 language code of the giscus interface.</param>
/// <param name="Loading">UTF-8 loading mode; <c>lazy</c> waits until the comments scroll into view.</param>
/// <param name="Theme">
/// UTF-8 giscus theme name or stylesheet address. The default <c>preferred_color_scheme</c> follows the site's light or dark
/// scheme, including changes made with the theme's palette toggle.
/// </param>
/// <param name="DarkTheme">UTF-8 giscus theme used when the site is in its dark scheme; empty uses <paramref name="Theme"/> for both schemes.</param>
/// <param name="EnabledByDefault">When true every page gets comments unless its frontmatter says <c>comments: false</c>; when false only pages with <c>comments: true</c> do.</param>
[System.Diagnostics.DebuggerDisplay("CommentsOptions: {ToString(),nq}")]
public sealed record CommentsOptions(
    byte[] Repo,
    byte[] RepoId,
    byte[] Category,
    byte[] CategoryId,
    byte[] Mapping,
    bool Strict,
    bool ReactionsEnabled,
    byte[] InputPosition,
    byte[] Language,
    byte[] Loading,
    byte[] Theme,
    byte[] DarkTheme,
    bool EnabledByDefault)
{
    /// <summary>Gets the theme value that follows the site's color scheme.</summary>
    public static byte[] PreferredColorSchemeTheme { get; } = [.. "preferred_color_scheme"u8];

    /// <summary>Creates options for a repository with the giscus defaults and comments on every page.</summary>
    /// <param name="repo">UTF-8 <c>owner/name</c> of the GitHub repository.</param>
    /// <param name="repoId">UTF-8 repository ID.</param>
    /// <param name="category">UTF-8 discussion category name.</param>
    /// <param name="categoryId">UTF-8 discussion category ID.</param>
    /// <returns>The options.</returns>
    public static CommentsOptions Create(
        ReadOnlySpan<byte> repo,
        ReadOnlySpan<byte> repoId,
        ReadOnlySpan<byte> category,
        ReadOnlySpan<byte> categoryId) =>
        new(
            repo.ToArray(),
            repoId.ToArray(),
            category.ToArray(),
            categoryId.ToArray(),
            [.. "pathname"u8],
            false,
            true,
            [.. "bottom"u8],
            [.. "en"u8],
            [.. "lazy"u8],
            PreferredColorSchemeTheme,
            [],
            true);
}
