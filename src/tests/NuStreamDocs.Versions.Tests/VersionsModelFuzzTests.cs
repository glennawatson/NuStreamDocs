// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Versions.Tests;

/// <summary>Checks that version entries round-trip without changing names, titles, or aliases.</summary>
public class VersionsModelFuzzTests
{
    /// <summary>Generated cases per property.</summary>
    private const int Samples = 256;

    /// <summary>Maximum generated text length.</summary>
    private const int NameLength = 24;

    /// <summary>Preserves UTF-8 aliases and punctuation across the JSON wire format.</summary>
    [Test]
    public void ManifestsRoundTripEscapedAliases()
    {
        const int MaximumAliases = 9;
        var title = Gen.String[Gen.Char['α', 'ω'], 1, NameLength];
        var alias = Gen.String[Gen.OneOf('a', '"', '\\', 'β', '&', '\n'), 1, NameLength];
        Gen.Select(Gen.Int, title, alias.Array[1, MaximumAliases])
            .Sample(
                static sample =>
                {
                    var (version, label, aliases) = sample;
                    var entry = new VersionEntry(
                        version.ToString(CultureInfo.InvariantCulture),
                        label,
                        Array.ConvertAll(aliases, Encoding.UTF8.GetBytes));
                    ArrayBufferWriter<byte> output = new();
                    VersionsManifest.WriteToUtf8([entry], output);
                    var decoded = VersionsManifest.ReadFromUtf8(output.WrittenSpan);
                    return decoded is [var restored]
                        && restored.Version == entry.Version
                        && restored.Title == entry.Title
                        && Array.ConvertAll(restored.Aliases, Encoding.UTF8.GetString).AsSpan().SequenceEqual(aliases);
                },
                iter: Samples);
    }

    /// <summary>Upsert changes only the matching version or appends a new one.</summary>
    [Test]
    public void UpsertPreservesAllOtherEntryPositions()
    {
        const int MaximumVersions = 12;
        var label = Gen.String[Gen.Char.AlphaNumeric, 1, NameLength];
        Gen.Select(label.Array[0, MaximumVersions], label, Gen.Int[0, MaximumVersions])
            .Sample(
                static sample =>
                {
                    var (labels, replacement, selected) = sample;
                    var input = new VersionEntry[labels.Length];
                    for (var i = 0; i < labels.Length; i++)
                    {
                        input[i] = new(i.ToString(CultureInfo.InvariantCulture), labels[i], []);
                    }

                    var entry = new VersionEntry(selected.ToString(CultureInfo.InvariantCulture), replacement, []);
                    var updated = VersionsManifest.Upsert(input, entry);
                    var index = Math.Min(selected, input.Length);
                    var expectedLength = index == input.Length ? input.Length + 1 : input.Length;
                    if (updated.Length != expectedLength || updated[index] != entry)
                    {
                        return false;
                    }

                    for (var i = 0; i < input.Length; i++)
                    {
                        if (i != index && updated[i] != input[i])
                        {
                            return false;
                        }
                    }

                    return true;
                },
                iter: Samples);
    }
}
