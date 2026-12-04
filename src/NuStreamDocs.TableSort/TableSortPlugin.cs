// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.TableSort;

/// <summary>Lets readers click a table column header to sort the table, and loads the script only on pages that have a table.</summary>
[System.Diagnostics.DebuggerDisplay("TableSortPlugin: {Name}")]
public sealed class TableSortPlugin : IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Markup a page body needs before the script is worth loading when every table is sortable.</summary>
    private static readonly byte[] AnyTableMarker = [.. "<table"u8];

    /// <summary>Output path of the script.</summary>
    private static readonly FilePath ScriptFilePath = new("assets/javascripts/nstd-table-sort.js");

    /// <summary>Output path of the stylesheet.</summary>
    private static readonly FilePath StylesheetFilePath = new("assets/stylesheets/nstd-table-sort.css");

    /// <summary>Bytes of the head fragment this plugin writes.</summary>
    private readonly byte[] _headExtra;

    /// <summary>Markup that marks a page body as using the script.</summary>
    private readonly byte[] _bodyMarker;

    /// <summary>Range of the escaped body marker within the head fragment.</summary>
    private readonly Range _escapedBodyMarker;

    /// <summary>Initializes a new instance of the <see cref="TableSortPlugin"/> class with default options.</summary>
    public TableSortPlugin()
        : this(TableSortOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TableSortPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public TableSortPlugin(TableSortOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _headExtra = BuildHeadExtra(options, out var escapedClass);
        _bodyMarker = options.AllTables ? AnyTableMarker : options.SortableClass;
        _escapedBodyMarker = options.AllTables || _headExtra.AsSpan(escapedClass).Length == _bodyMarker.AsSpan().Length
            ? default
            : escapedClass;
        StaticAssets =
        [
            (ScriptFilePath, [.. TableSortAssets.Script]),
            (StylesheetFilePath, [.. TableSortAssets.Stylesheet]),
        ];
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "table-sort"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PageStylesheetPruner.PostRenderPriority;

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets { get; }

    /// <summary>Gets the bytes that open the page body.</summary>
    private static ReadOnlySpan<byte> BodyOpen => "<body"u8;

    /// <inheritdoc/>
    public void WriteHeadExtra(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(_headExtra);
    }

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> html)
    {
        var bodyStart = html.IndexOf(BodyOpen);
        return bodyStart >= 0
               && html[..bodyStart].IndexOf(_headExtra) >= 0
               && !HasBodyMarker(html[bodyStart..]);
    }

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var html = context.Html;
        var output = context.Output;
        var bodyStart = html.IndexOf(BodyOpen);
        var head = bodyStart < 0 ? html : html[..bodyStart];
        var start = head.IndexOf(_headExtra);
        if (start < 0)
        {
            output.Write(html);
            return;
        }

        output.Write(html[..start]);
        output.Write(html[(start + _headExtra.Length)..]);
    }

    /// <summary>Builds the stylesheet link and script tag written into the page head.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="escapedClass">Range of the escaped opt-in class within the fragment.</param>
    /// <returns>The head fragment bytes.</returns>
    private static byte[] BuildHeadExtra(TableSortOptions options, out Range escapedClass)
    {
        ArrayBufferWriter<byte> sink = new();
        sink.Write("<link rel=\"stylesheet\" href=\"/"u8);
        sink.Write(TableSortAssets.StylesheetPath);
        sink.Write("\">\n<script defer src=\"/"u8);
        sink.Write(TableSortAssets.ScriptPath);
        sink.Write("\" data-all=\""u8);
        sink.Write(options.AllTables ? "true"u8 : "false"u8);
        sink.Write("\" data-sortable-class=\""u8);
        var classStart = sink.WrittenCount;
        XmlEntityEscaper.WriteEscaped(sink, options.SortableClass, XmlEntityEscaper.Mode.HtmlAttribute);
        escapedClass = classStart..sink.WrittenCount;
        sink.Write("\" data-no-sort-class=\""u8);
        XmlEntityEscaper.WriteEscaped(sink, options.OptOutClass, XmlEntityEscaper.Mode.HtmlAttribute);
        sink.Write("\"></script>\n"u8);
        return sink.WrittenSpan.ToArray();
    }

    /// <summary>Checks whether the body contains the table marker or the class's escaped HTML form.</summary>
    /// <param name="body">Rendered page body.</param>
    /// <returns>True when the sorting assets may be needed.</returns>
    private bool HasBodyMarker(ReadOnlySpan<byte> body)
    {
        if (body.IndexOf(_bodyMarker) >= 0)
        {
            return true;
        }

        var escaped = _headExtra.AsSpan(_escapedBodyMarker);
        return !escaped.IsEmpty && body.IndexOf(escaped) >= 0;
    }
}
