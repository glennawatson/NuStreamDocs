// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.GitInfo.Tests;

/// <summary>Checks the public record contracts used by GitInfo.</summary>
public class GitInfoRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Rendering a copied metadata record displays the chosen date and only the enabled contributors.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnlyEnabledMetadataFieldsAreRendered() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, showAuthors) = sample;
                    var author = Encoding.UTF8.GetBytes($"Author-{label}");
                    var data = new GitPageMetadata("2024-01-01"u8.ToArray(), [author]);
                    var copy = data with { LastUpdatedIsoDate = "2025-02-03"u8.ToArray() };
                    var options = GitInfoOptions.Default with { EmitMetaTag = true, EmitFooter = true, EmitContributors = showAuthors };
                    ArrayBufferWriter<byte> output = new();
                    GitInfoHtmlRewriter.RewritePage("<head></head><body></body>"u8, copy, options, output);
                    var html = Encoding.UTF8.GetString(output.WrittenSpan);
                    return html.Contains("2025-02-03", StringComparison.Ordinal)
                        && html.Contains(Encoding.UTF8.GetString(author), StringComparison.Ordinal) == showAuthors
                        && data.LastUpdatedIsoDate.AsSpan().SequenceEqual("2024-01-01"u8)
                        && ReferenceEquals(copy.Contributors, data.Contributors);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
