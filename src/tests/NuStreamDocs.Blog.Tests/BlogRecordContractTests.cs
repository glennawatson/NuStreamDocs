// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Checks the public record contracts used by Blog.</summary>
public class BlogRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>The same generated title is valid in either archive mode; replacing it with empty bytes is rejected by name.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SharedGenerationOptionsValidateMissingTitleWithoutChangingTheSource() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (title, archives) = sample;
                    var source = new BlogGenerationOptions("posts", "docs", "index.md", Encoding.UTF8.GetBytes(title), archives, "archives", "other"u8.ToArray());
                    source.Validate();
                    var invalid = source with { IndexTitle = [] };
                    try
                    {
                        invalid.Validate();
                    }
                    catch (ArgumentException error)
                    {
                        return error.ParamName == nameof(source.IndexTitle) && Encoding.UTF8.GetString(source.IndexTitle) == title
                            && ReferenceEquals(source.ArchiveFallbackSlug, invalid.ArchiveFallbackSlug);
                    }

                    return false;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
