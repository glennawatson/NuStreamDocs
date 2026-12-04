// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Tests option validation at the blog generator boundary.</summary>
public class BlogGenerationOptionsTests
{
    /// <summary>Each absent option is identified before any files are read.</summary>
    /// <param name="name">Option made empty for this case.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(nameof(BlogGenerationOptions.PostsRoot))]
    [Arguments(nameof(BlogGenerationOptions.DocsRoot))]
    [Arguments(nameof(BlogGenerationOptions.IndexPath))]
    [Arguments(nameof(BlogGenerationOptions.IndexTitle))]
    [Arguments(nameof(BlogGenerationOptions.ArchiveRoot))]
    [Arguments(nameof(BlogGenerationOptions.ArchiveFallbackSlug))]
    public async Task IdentifiesMissingOption(string name)
    {
        BlogGenerationOptions options = new("docs/posts", "docs", "docs/index.md", [.. "Blog"u8], true, "docs/tags", [.. "tag"u8]);
        var invalid = name switch
        {
            nameof(BlogGenerationOptions.PostsRoot) => options with { PostsRoot = default },
            nameof(BlogGenerationOptions.DocsRoot) => options with { DocsRoot = default },
            nameof(BlogGenerationOptions.IndexPath) => options with { IndexPath = default },
            nameof(BlogGenerationOptions.IndexTitle) => options with { IndexTitle = [] },
            nameof(BlogGenerationOptions.ArchiveRoot) => options with { ArchiveRoot = default },
            _ => options with { ArchiveFallbackSlug = null! },
        };

        var error = await Assert.That(invalid.Validate).Throws<ArgumentException>();
        await Assert.That(error!.ParamName).IsEqualTo(name);
    }
}
