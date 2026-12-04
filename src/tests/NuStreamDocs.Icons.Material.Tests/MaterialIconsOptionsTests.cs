// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Icons.Material.Tests;

/// <summary>Tests the public stylesheet URL ownership contract.</summary>
public class MaterialIconsOptionsTests
{
    /// <summary>Mutating a returned built-in URL does not change later results.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveStylesheetUrl_BuiltInFamily_ReturnsIndependentArray()
    {
        var options = MaterialIconsOptions.Default;
        var first = options.ResolveStylesheetUrl();
        var second = options.ResolveStylesheetUrl();

        first[0] = 0;

        await Assert.That(second.AsSpan().SequenceEqual("https://fonts.googleapis.com/css2?family=Material+Symbols+Outlined"u8)).IsTrue();
    }

    /// <summary>An explicit URL is returned without changing its array identity.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ResolveStylesheetUrl_ExplicitOverride_ReturnsSuppliedArray()
    {
        byte[] url = [.. "/assets/material.css"u8];
        var options = MaterialIconsOptions.Default with { StylesheetUrlOverride = url };

        await Assert.That(options.ResolveStylesheetUrl()).IsSameReferenceAs(url);
    }
}
