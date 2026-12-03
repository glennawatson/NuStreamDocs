// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.ExternalLinks;

/// <summary>The stylesheet for the hidden screen reader label and the optional icon.</summary>
internal static class ExternalLinksStylesheet
{
    /// <summary>Gets the stylesheet's path in the output.</summary>
    public static ReadOnlySpan<byte> Path => "assets/stylesheets/nstd-external-links.css"u8;

    /// <summary>Gets the class that every processed link carries and that marks a page as using the stylesheet.</summary>
    public static ReadOnlySpan<byte> LinkClass => "nd-external"u8;

    /// <summary>Gets the class that adds the icon.</summary>
    public static ReadOnlySpan<byte> IconClass => "nd-external--icon"u8;

    /// <summary>Gets the stylesheet.</summary>
    public static ReadOnlySpan<byte> Css =>
        """
        .nd-external__label{position:absolute;width:1px;height:1px;margin:-1px;padding:0;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0}
        a.nd-external--icon::after{content:"\2197";display:inline-block;margin-inline-start:.15em;font-size:.8em;text-decoration:none}
        """u8;
}
