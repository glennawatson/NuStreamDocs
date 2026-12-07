// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Icons.MaterialDesign.Tests;

/// <summary>Checks embedded SVG output and custom catalogue snapshots against generated inputs.</summary>
public sealed class MdiIconModelFuzzTests
{
    /// <summary>Replay seed for catalogue properties.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of generated catalogues per property.</summary>
    private const int Samples = 128;

    /// <summary>Largest generated catalogue.</summary>
    private const int MaxIcons = 24;

    /// <summary>Largest generated coordinate.</summary>
    private const int MaxCoordinate = 23;

    /// <summary>Maximum size of a project icon namespace.</summary>
    private const int MaxPrefix = 18;

    /// <summary>Longest icon name in the embedded catalog.</summary>
    private const int LongestCatalogName = 42;

    /// <summary>Checks that embedded hits emit a complete SVG and misses do not change an occupied sink.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Test]
    public void EmbeddedResolverWritesExactSvgAndLeavesMissUntouched() =>
        Gen.OneOf([.. MdiIconLookupTests.IconNames()]).Sample(
            static name =>
            {
                var key = Encoding.UTF8.GetBytes(name);
                var missing = Encoding.UTF8.GetBytes(name.ToUpperInvariant());
                var output = new ArrayBufferWriter<byte>();
                var resolver = new MdiIconResolver();
                var found = MdiIconBundle.TryGet(key, out var path) && resolver.TryResolve(key, output);
                var expected =
                    $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"{Encoding.UTF8.GetString(path)}\"/></svg>";
                return found && !resolver.TryResolve(missing, output)
                    && output.WrittenSpan.SequenceEqual(Encoding.UTF8.GetBytes(expected));
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>An invalid icon name of any catalog length leaves the caller's output unchanged.</summary>
    /// <param name="cancellationToken">Cancels generated lookups.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MissingNamesAcrossLengthBucketsLeaveOutputUnchanged(CancellationToken cancellationToken) =>
        Gen.String[Gen.Char.AlphaNumeric, 1, LongestCatalogName].Sample(
            sample =>
            {
                var name = Encoding.ASCII.GetBytes(sample.PadRight(LongestCatalogName, '-'));
                name[0] = (byte)'!';
                ArrayBufferWriter<byte> output = new();
                output.Write("prefix"u8);
                MdiIconResolver resolver = new();
                for (var length = 1; length <= name.Length; length++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var key = name.AsSpan(0, length);
                    if (MdiIconBundle.TryGet(key, out _) || resolver.TryResolve(key, output))
                    {
                        return false;
                    }
                }

                return output.WrittenSpan.SequenceEqual("prefix"u8);
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Checks that custom keys and paths are copied and that resuming a builder does not change its earlier lookups.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Test]
    public void CustomCataloguesOwnInputAndRetainEachSnapshot() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaxPrefix], Gen.Int[1, MaxIcons], Gen.Int[1, MaxCoordinate]).Sample(
            static sample => VerifySnapshots(sample.Item1, sample.Item2, sample.Item3),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Builds a generated catalogue, then replaces its first icon and adds a new one.</summary>
    /// <param name="prefix">Project icon namespace.</param>
    /// <param name="count">Number of original icons.</param>
    /// <param name="coordinate">Starting coordinate for generated paths.</param>
    /// <returns>True if both snapshots match their respective expected catalogues.</returns>
    private static bool VerifySnapshots(string prefix, int count, int coordinate)
    {
        var keys = new byte[count][];
        var paths = new byte[count][];
        var builder = new MdiIconLookupBuilder();
        for (var index = 0; index < count; index++)
        {
            keys[index] = Encoding.UTF8.GetBytes($"local-{prefix}-{index}");
            paths[index] = Encoding.UTF8.GetBytes($"M{coordinate},0H{index}Z");
            byte[] inputKey = [.. keys[index]];
            byte[] inputPath = [.. paths[index]];
            _ = builder.Add(inputKey, inputPath);
            inputKey.AsSpan().Clear();
            inputPath.AsSpan().Clear();
        }

        var original = builder.Build();
        var sameRevision = builder.Build();
        var extra = Encoding.UTF8.GetBytes($"local-{prefix}-extra");
        var replacement = "M0,0L1,1Z"u8;
        _ = builder.Add(keys[0], replacement).Add(extra, paths[^1]);
        var resumed = builder.Build();
        return MatchesOriginal(original, keys, paths, extra)
            && MatchesOriginal(sameRevision, keys, paths, extra)
            && resumed.Count == count + 1
            && resumed.TryGet(keys[0], out var newPath)
            && newPath.SequenceEqual(replacement)
            && resumed.TryGet(extra, out var extraPath)
            && extraPath.SequenceEqual(paths[^1]);
    }

    /// <summary>Checks every original entry in reverse order and checks that the extra key misses.</summary>
    /// <param name="lookup">Original catalogue snapshot.</param>
    /// <param name="keys">Expected names.</param>
    /// <param name="paths">Expected path for each name.</param>
    /// <param name="extra">Name that appears only in the next revision.</param>
    /// <returns>True if the snapshot still matches the original catalogue.</returns>
    private static bool MatchesOriginal(MdiIconLookup lookup, byte[][] keys, byte[][] paths, byte[] extra)
    {
        if (lookup.Count != keys.Length || lookup.TryGet(extra, out _))
        {
            return false;
        }

        for (var index = keys.Length - 1; index >= 0; index--)
        {
            if (!lookup.TryGet(keys[index], out var path) || !path.SequenceEqual(paths[index]))
            {
                return false;
            }
        }

        return true;
    }
}
