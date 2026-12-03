// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.ExternalLinks;

/// <summary>Configuration for <see cref="ExternalLinksPlugin"/>.</summary>
/// <param name="AddTarget">True to add <c>target="_blank"</c> to external links that have no <c>target</c>.</param>
/// <param name="Rel">UTF-8 space-separated <c>rel</c> tokens merged into every external link; empty to leave <c>rel</c> alone.</param>
/// <param name="HiddenLabel">UTF-8 text read aloud by screen readers after the link text; empty for none.</param>
/// <param name="AddIcon">True to add the class that shows a small arrow after the link text.</param>
/// <param name="SkipClasses">UTF-8 CSS classes that exclude a link from processing.</param>
/// <param name="InternalHosts">UTF-8 host names, besides the site's own host, that count as internal.</param>
[System.Diagnostics.DebuggerDisplay("ExternalLinksOptions: {ToString(),nq}")]
public sealed record ExternalLinksOptions(
    bool AddTarget,
    byte[] Rel,
    byte[] HiddenLabel,
    bool AddIcon,
    byte[][] SkipClasses,
    byte[][] InternalHosts)
{
    /// <summary>Gets the default <c>rel</c> tokens.</summary>
    public static byte[] DefaultRel { get; } = [.. "noopener noreferrer"u8];

    /// <summary>Gets the default hidden screen reader label.</summary>
    public static byte[] DefaultHiddenLabel { get; } = [.. "(opens in a new tab)"u8];

    /// <summary>Gets the default skip class.</summary>
    public static byte[] DefaultSkipClass { get; } = [.. "no-external"u8];

    /// <summary>Gets the default options: new tab, <c>noopener noreferrer</c>, a hidden label, no icon, and the <c>no-external</c> skip class.</summary>
    public static ExternalLinksOptions Default => new(true, DefaultRel, DefaultHiddenLabel, false, [DefaultSkipClass], []);
}
