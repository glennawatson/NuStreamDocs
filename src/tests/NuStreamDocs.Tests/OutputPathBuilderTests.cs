// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Checks output path composition with default path values.</summary>
public class OutputPathBuilderTests
{
    /// <summary>Default paths compose like empty paths.</summary>
    /// <param name="root">Output directory or null for the default wrapper.</param>
    /// <param name="relative">Source-relative file or null for the default wrapper.</param>
    /// <param name="expected">Output with forward-slash separators.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null, "about.md", "/about.html")]
    [Arguments("output", null, "output/")]
    [Arguments(null, null, "/")]
    public async Task FlatUrls_DefaultPaths_ComposeAnEmptySegment(string? root, string? relative, string expected)
    {
        var outputRoot = root is null ? default(DirectoryPath) : DirectoryPath.FromString(root);
        var source = relative is null ? default(FilePath) : FilePath.FromString(relative);

        var output = OutputPathBuilder.ForFlatUrls(outputRoot, source).Replace('\\', '/');

        await Assert.That(output.Value).IsEqualTo(expected);
    }
}
