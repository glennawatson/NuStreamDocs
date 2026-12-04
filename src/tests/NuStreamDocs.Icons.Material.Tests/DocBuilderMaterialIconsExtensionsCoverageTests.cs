// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;

namespace NuStreamDocs.Icons.Material.Tests;

/// <summary>Coverage for DocBuilderMaterialIconsExtensions.UseMaterialIcons(builder).</summary>
public class DocBuilderMaterialIconsExtensionsCoverageTests
{
    /// <summary>No-arg UseMaterialIcons registers the default plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseMaterialIconsDefault()
    {
        var b = new DocBuilder().UseMaterialIcons();
        await Assert.That(b).IsNotNull();
    }

    /// <summary>The configuration overload starts from the default options and returns the same builder.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseMaterialIconsConfigure_ReceivesDefaultOptions()
    {
        var builder = new DocBuilder();
        var defaultStyle = MaterialIconStyle.Classic;

        var returned = builder.UseMaterialIcons(options =>
        {
            defaultStyle = options.Style;
            return options with { Style = MaterialIconStyle.SymbolsSharp };
        });

        await Assert.That(returned).IsSameReferenceAs(builder);
        await Assert.That(defaultStyle).IsEqualTo(MaterialIconStyle.SymbolsOutlined);
    }
}
