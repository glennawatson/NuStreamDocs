// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.TableSort;

/// <summary>Configuration for <see cref="TableSortPlugin"/>.</summary>
/// <param name="AllTables">True to make every table with a header sortable; false to sort only tables that carry <paramref name="SortableClass"/>.</param>
/// <param name="SortableClass">UTF-8 CSS class that opts a table in when <paramref name="AllTables"/> is false.</param>
/// <param name="OptOutClass">UTF-8 CSS class that keeps a table from being sorted.</param>
[System.Diagnostics.DebuggerDisplay("TableSortOptions: {ToString(),nq}")]
public sealed record TableSortOptions(bool AllTables, byte[] SortableClass, byte[] OptOutClass)
{
    /// <summary>Gets the default class that opts a table in.</summary>
    public static byte[] DefaultSortableClass { get; } = [.. "sortable"u8];

    /// <summary>Gets the default class that opts a table out.</summary>
    public static byte[] DefaultOptOutClass { get; } = [.. "no-sort"u8];

    /// <summary>Gets the default options: every table is sortable unless it carries the <c>no-sort</c> class.</summary>
    public static TableSortOptions Default => new(true, DefaultSortableClass, DefaultOptOutClass);

    /// <summary>Gets options that sort only tables carrying the <c>sortable</c> class.</summary>
    public static TableSortOptions OptIn => new(false, DefaultSortableClass, DefaultOptOutClass);
}
