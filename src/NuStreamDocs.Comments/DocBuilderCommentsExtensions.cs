// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;

namespace NuStreamDocs.Comments;

/// <summary>Builder extension that registers <see cref="CommentsPlugin"/>.</summary>
public static class DocBuilderCommentsExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Registers giscus comments for a repository with the default options.</summary>
        /// <param name="repo">UTF-8 <c>owner/name</c> of the GitHub repository.</param>
        /// <param name="repoId">UTF-8 repository ID from the giscus setup page.</param>
        /// <param name="category">UTF-8 discussion category name.</param>
        /// <param name="categoryId">UTF-8 discussion category ID from the giscus setup page.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseGiscus(
            ReadOnlySpan<byte> repo,
            ReadOnlySpan<byte> repoId,
            ReadOnlySpan<byte> category,
            ReadOnlySpan<byte> categoryId) =>
            builder.UsePlugin(new CommentsPlugin(CommentsOptions.Create(repo, repoId, category, categoryId)));

        /// <summary>Registers giscus comments with the supplied options.</summary>
        /// <param name="options">Plugin options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseGiscus(CommentsOptions options) =>
            builder.UsePlugin(new CommentsPlugin(options));
    }
}
