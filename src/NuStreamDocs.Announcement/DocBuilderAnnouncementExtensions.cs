// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;

namespace NuStreamDocs.Announcement;

/// <summary>Builder extension that registers <see cref="AnnouncementPlugin"/>.</summary>
public static class DocBuilderAnnouncementExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Registers the announcement plugin with no site-wide bar; pages opt in with <c>banner:</c> frontmatter.</summary>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseAnnouncement() => builder.UsePlugin(new AnnouncementPlugin(AnnouncementOptions.PageOnly));

        /// <summary>Registers the announcement plugin with the supplied options.</summary>
        /// <param name="options">Plugin options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseAnnouncement(AnnouncementOptions options) => builder.UsePlugin(new AnnouncementPlugin(options));

        /// <summary>Registers a dismissible site-wide announcement.</summary>
        /// <param name="id">UTF-8 identifier the dismissal is remembered under.</param>
        /// <param name="content">UTF-8 inline Markdown shown in the bar.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseAnnouncement(byte[] id, byte[] content)
        {
            ArgumentNullException.ThrowIfNull(id);
            ArgumentNullException.ThrowIfNull(content);
            return builder.UseAnnouncement(new(id, content, true));
        }

        /// <summary>Registers a dismissible site-wide announcement.</summary>
        /// <param name="id">UTF-8 identifier the dismissal is remembered under.</param>
        /// <param name="content">UTF-8 inline Markdown shown in the bar.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseAnnouncement(ReadOnlySpan<byte> id, ReadOnlySpan<byte> content) =>
            builder.UseAnnouncement(new([.. id], [.. content], true));
    }
}
