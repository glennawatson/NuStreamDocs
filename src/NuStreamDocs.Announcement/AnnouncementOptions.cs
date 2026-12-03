// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Announcement;

/// <summary>Configuration for <see cref="AnnouncementPlugin"/>.</summary>
/// <param name="Id">UTF-8 identifier the browser remembers a dismissal under; change it to show the bar again to everyone. Required when <paramref name="Dismissible"/> is true.</param>
/// <param name="Content">UTF-8 inline Markdown shown in the site-wide bar, such as <c>New release: [read the notes](/blog/)</c>. Empty for no site-wide bar.</param>
/// <param name="Dismissible">When true, readers get a close button and the choice is remembered in <c>localStorage</c>.</param>
[System.Diagnostics.DebuggerDisplay("AnnouncementOptions: {ToString(),nq}")]
public sealed record AnnouncementOptions(byte[] Id, byte[] Content, bool Dismissible)
{
    /// <summary>Gets options with no site-wide bar, so only pages that set <c>banner:</c> in their frontmatter show one.</summary>
    public static AnnouncementOptions PageOnly => new([], [], false);
}
