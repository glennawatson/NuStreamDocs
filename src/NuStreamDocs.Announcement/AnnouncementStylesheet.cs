// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Announcement;

/// <summary>Default styles for the announcement bar, built on the Material 3 color tokens with Material and plain fallbacks.</summary>
internal static class AnnouncementStylesheet
{
    /// <summary>Gets the stylesheet's path in the output.</summary>
    public static ReadOnlySpan<byte> Path => "assets/extensions/announcement.css"u8;

    /// <summary>Gets the stylesheet.</summary>
    public static ReadOnlySpan<byte> Css =>
        """
        .nd-announce{position:relative;display:block;box-sizing:border-box;padding:.55rem 2.75rem;text-align:center;font-size:.875rem;line-height:1.4;
        background:var(--md-sys-color-primary-container,var(--md-primary-fg-color,#e8def8));color:var(--md-sys-color-on-primary-container,var(--md-primary-bg-color,#1d192b))}
        .nd-announce[hidden]{display:none}
        .nd-announce__text{margin:0}
        .nd-announce a{color:inherit;font-weight:600;text-decoration:underline}
        .nd-announce__close{position:absolute;inset-block:0;inset-inline-end:.5rem;display:inline-flex;align-items:center;justify-content:center;
        width:2rem;margin:auto 0;height:2rem;padding:0;border:0;border-radius:50%;background:transparent;color:inherit;font:inherit;font-size:1.25rem;line-height:1;cursor:pointer}
        .nd-announce__close:hover{background:rgba(127,127,127,.2)}
        .nd-announce__close:focus-visible{outline:2px solid currentColor;outline-offset:2px}
        """u8;
}
