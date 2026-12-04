// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using NuStreamDocs.Common;
using NuStreamDocs.Templating;
using NuStreamDocs.Theme.Common;

namespace NuStreamDocs.Theme.Material;

/// <summary>Material theme: compiled page + partial templates plus the bundled CSS / JS assets.</summary>
[System.Diagnostics.DebuggerDisplay("MaterialTheme: {Page}")]
public sealed class MaterialTheme : IThemePackage
{
    /// <summary>Static asset paths shipped by the theme.</summary>
    private static readonly FilePath[] StaticAssetPaths =
    [
        "assets/stylesheets/material.min.css",
        "assets/stylesheets/palette.min.css",
        "assets/stylesheets/extras.css",
        "assets/javascripts/material.min.js"
    ];

    /// <summary>Static assets as an indexable snapshot for write-out loops.</summary>
    private readonly (FilePath RelativePath, byte[] Bytes)[] _staticAssetEntries;

    /// <summary>Initializes a new instance of the <see cref="MaterialTheme"/> class.</summary>
    /// <param name="page">Compiled top-level page template.</param>
    /// <param name="partials">Compiled partial templates.</param>
    /// <param name="staticAssets">Static-asset bundle keyed by relative path.</param>
    private MaterialTheme(
        Template page,
        Dictionary<byte[], Template> partials,
        Dictionary<FilePath, byte[]> staticAssets)
    {
        Page = page;
        Partials = partials;
        StaticAssets = new(staticAssets);
        _staticAssetEntries = ThemeModelLoader.BuildStaticAssetEntries(staticAssets);
    }

    /// <summary>Gets the compiled top-level page template.</summary>
    public Template Page { get; }

    /// <summary>Gets the compiled partial registry, keyed by UTF-8 partial-name bytes.</summary>
    public Dictionary<byte[], Template> Partials { get; }

    /// <summary>Gets the static-asset map, keyed by relative output path.</summary>
    public ReadOnlyDictionary<FilePath, byte[]> StaticAssets { get; }

    /// <inheritdoc/>
    (FilePath RelativePath, byte[] Bytes)[] IThemePackage.StaticAssetEntries => _staticAssetEntries;

    /// <summary>Loads and compiles the Material theme from its embedded resources.</summary>
    /// <returns>A ready-to-use <see cref="MaterialTheme"/>.</returns>
    public static MaterialTheme Load()
    {
        PartialLoader readBytes = EmbeddedAsset.ReadBytes;
        var page = ThemeModelLoader.LoadPage(readBytes);
        var partials = ThemeModelLoader.LoadStandardPartials(readBytes);
        var assets = ThemeModelLoader.LoadStaticAssets(StaticAssetPaths, readBytes);
        return new(page, partials, assets);
    }
}
