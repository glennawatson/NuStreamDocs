// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.MarkdownExtensions.Tabs;

/// <summary>Configuration options for <see cref="TabsPlugin"/>.</summary>
[System.Diagnostics.DebuggerDisplay("TabsOptions: LinkTabs={LinkTabs}")]
public sealed record TabsOptions
{
    /// <summary>Gets the shared default tab options, which leave tab linking off.</summary>
    public static TabsOptions Default { get; } = new();

    /// <summary>Gets a value indicating whether tabs with the same label switch together and the reader's choice is remembered across pages.</summary>
    public bool LinkTabs { get; init; }
}
