// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Logging;

namespace NuStreamDocs.Tests;

/// <summary>Checks the public record contracts used by the build pipeline.</summary>
public class CoreRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Scope copies keep their start timestamp and use byte content, not array identity, when comparing plugin names.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void TimingScopeUsesNameBytesAndTableIdentity() =>
        Gen.Select(Gen.Byte.Array[1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, differentTable) = sample;
                    var table = new PluginTimingTable();
                    var scope = table.Measure(name);
                    var next = scope with { Table = differentTable ? new PluginTimingTable() : table, PluginName = [.. name] };
                    var (recordedTable, recordedName) = next;
                    return (scope == next) == !differentTable
                        && (differentTable || scope.GetHashCode() == next.GetHashCode())
                        && ReferenceEquals(recordedTable, table) == !differentTable
                        && recordedName.AsSpan().SequenceEqual(name);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);

    /// <summary>Deconstruction and slicing agree for every generated valid offset, including empty slices at the end of the input.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ByteRangeDeconstructionSelectsTheSameInput() =>
        Gen.Select(Gen.Byte.Array[1, MaximumLength], Gen.Byte, Gen.Byte)
            .Sample(
                static sample =>
                {
                    var (source, offset, size) = sample;
                    var start = offset % (source.Length + 1);
                    var length = size % (source.Length - start + 1);
                    var range = new ByteRange(start, length);
                    var (actualStart, count) = range;
                    var empty = range with { Length = 0 };
                    return actualStart == start && count == length && empty.IsEmpty
                        && range.AsSpan(source).SequenceEqual(source.AsSpan(start, length));
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
