// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Bibliography.Model;

namespace NuStreamDocs.Bibliography.Tests;

/// <summary>Checks the public record contracts used by Bibliography.</summary>
public class BibliographyRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Generated locators retain the cited slice; personal and institutional author copies preserve their distinct name rules.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void LocatorAndAuthorCopiesKeepTheirDocumentMeaning() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, institutional) = sample;
                    var author = institutional ? PersonName.Institutional(label) : PersonName.Of(label, label);
                    var same = author with { Given = author.Given };
                    var (family, given, suffix, literal) = same;
                    var text = Encoding.UTF8.GetBytes(label);
                    var locator = new CitationLocator(LocatorKind.None, 0, text.Length);
                    var (_, start, length) = locator;
                    var options = BibliographyOptions.Default;
                    var strict = options with { WarnOnMissing = !options.WarnOnMissing };
                    return Encoding.UTF8.GetString(institutional ? literal : family) == label
                        && (institutional ? given.Length == 0 : literal.Length == 0)
                        && same == author && same.IsInstitutional == institutional && suffix.Length == 0
                        && locator.HasValue && !CitationLocator.None.HasValue && text.AsSpan(start, length).SequenceEqual(text)
                        && ReferenceEquals(strict.Database, options.Database) && ReferenceEquals(strict.Style, options.Style)
                        && strict.WarnOnMissing != options.WarnOnMissing;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
