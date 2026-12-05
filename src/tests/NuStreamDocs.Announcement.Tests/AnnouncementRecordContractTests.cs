// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Announcement.Tests;

/// <summary>Checks the public record contracts used by Announcement.</summary>
public class AnnouncementRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>A copied announcement changes dismissibility without replacing the rendered text or mutating the source options.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CopyingDismissibilityChangesOnlyTheRenderedCloseControl() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, dismissible) = sample;
                    var content = Encoding.UTF8.GetBytes(name);
                    var original = new AnnouncementOptions("notice"u8.ToArray(), content, !dismissible);
                    var edited = original with { Dismissible = dismissible };
                    ArrayBufferWriter<byte> output = new();
                    new AnnouncementPlugin(edited).PostRender(new("page.md", [], "<body></body>"u8, output));
                    var html = Encoding.UTF8.GetString(output.WrittenSpan);
                    return html.Contains(name, StringComparison.Ordinal)
                        && html.Contains("localStorage", StringComparison.Ordinal) == dismissible
                        && ReferenceEquals(edited.Content, original.Content)
                        && original.Dismissible != edited.Dismissible;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
