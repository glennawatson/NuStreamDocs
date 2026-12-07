// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>Checks the public record contracts used by Autorefs.</summary>
public class AutorefsRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>A captured set survives registry clearing; each generated defined or missing reference is counted by the rewriter.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CapturedReferencesAndRewriteTotalsTrackTheRegisteredAnchor() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, define) = sample;
                    var registry = new AutorefsRegistry();
                    var id = Encoding.UTF8.GetBytes(name);
                    var url = "page/"u8.ToArray();
                    registry.Register(id, url, id);
                    var snapshot = registry.CaptureReferences();
                    if (!define)
                    {
                        registry.Clear();
                    }

                    ArrayBufferWriter<byte> output = new();
                    var source = Encoding.UTF8.GetBytes($"<a href=\"@autoref:{name}\">link</a>");
                    var (resolved, missing) = AutorefsRewriter.RewriteSpan(source, registry, output, NullLogger.Instance, "index.html");
                    registry.Clear();
                    var captured = snapshot[0];
                    return resolved == (define ? 1 : 0) && missing == (define ? 0 : 1)
                        && snapshot.Count == 1 && captured.Id.Span.SequenceEqual(id)
                        && captured.PageUrl.Span.SequenceEqual(url) && captured.Fragment.Span.SequenceEqual(id);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
