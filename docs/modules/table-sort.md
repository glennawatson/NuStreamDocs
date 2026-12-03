# Sortable Tables (`NuStreamDocs.TableSort`)

**Package**: `NuStreamDocs.TableSort`

## What It Does

Long ranked lists and spec tables are easier to read when the reader can sort them. This package turns each column header of a table into a button. A click sorts the rows by that column, and a second click reverses the order.

The script is small and has no dependencies. It works like the Material for MkDocs "tablesort" recipe, with these details:

- Numbers sort by value, not as text. `1,589`, `7.4 s`, `$55,990` and `165kW` all sort as numbers. A column counts as numeric when every filled cell starts with a number.
- Other text sorts with the browser's locale rules, with numeric collation, so `item 2` comes before `item 10`.
- Empty cells always stay at the bottom.
- Header cells hold real `<button>` elements, so the keyboard works. Each header's `aria-sort` attribute shows `none`, `ascending` or `descending` to screen readers.
- A cell can set its own sort key with a `data-sort` attribute.
- The script runs again after every soft-router page change, so sorting works with `NuStreamDocs.Transitions`.

The script and its stylesheet are linked only on pages that have a table.

## Installation

```bash
dotnet add package NuStreamDocs.TableSort
```

```csharp
using NuStreamDocs.TableSort;

builder.UseTableSort();
```

Only tables with a `<thead>` are sorted. Markdown pipe tables always have one. Tables in the site header, navigation and footer are skipped.

## Options

```csharp
builder.UseTableSort(TableSortOptions.OptIn);

builder.UseTableSort(new TableSortOptions(
    AllTables: false,
    SortableClass: "sortable"u8.ToArray(),
    OptOutClass: "no-sort"u8.ToArray()));
```

| Option | Default | Meaning |
|---|---|---|
| `AllTables` | `true` | Sort every table. When `false`, only tables with the `SortableClass` are sorted. |
| `SortableClass` | `sortable` | The class that opts a table in when `AllTables` is `false`. |
| `OptOutClass` | `no-sort` | The class that keeps a table from being sorted. |

Markdown pipe tables cannot take an attribute list, so to opt a single table in or out, write it as an HTML table with the class:

```html
<table class="no-sort">
  ...
</table>
```

## Styling

The stylesheet adds a small arrow to each header button and a focus ring. Override `table button.nstd-sort` and `th[aria-sort]` in your own CSS to change them.
