// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;

namespace NuStreamDocs.Icons.FontAwesome.Tests;

/// <summary>Checks default and customized Font Awesome plugin registration.</summary>
public class DocBuilderFontAwesomeExtensionsCoverageTests
{
    /// <summary>Registering the default plugin returns the supplied builder for chaining.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseFontAwesomeDefaultReturnsOriginalBuilder()
    {
        var builder = new DocBuilder();
        await Assert.That(builder.UseFontAwesome()).IsSameReferenceAs(builder);
    }

    /// <summary>UseFontAwesome(builder, configure) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseFontAwesomeConfigure()
    {
        var b = new DocBuilder().UseFontAwesome(static o => o);
        await Assert.That(b).IsNotNull();
    }
}
