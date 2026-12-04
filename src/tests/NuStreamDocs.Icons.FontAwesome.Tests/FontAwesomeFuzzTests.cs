// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Icons.FontAwesome.Tests;

/// <summary>Checks Font Awesome stylesheet options against a generated page-head model.</summary>
public sealed class FontAwesomeFuzzTests
{
    /// <summary>Replay seed for stylesheet properties.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of generated option sets.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated stylesheet name length.</summary>
    private const int MaxName = 18;

    /// <summary>Gets head content already written by another plugin.</summary>
    private static ReadOnlySpan<byte> ExistingMarkup => "<meta charset=\"utf-8\">\n"u8;

    /// <summary>Checks that the stylesheet and each optional attribute can be omitted independently.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Test]
    public void LocalStylesheetOptionsAppendExactlyTheModeledAttributes() =>
        Gen.Select(
            Gen.String[Gen.Char.AlphaNumeric, 1, MaxName],
            Gen.Bool,
            Gen.OneOf(string.Empty, "anonymous", "use-credentials"),
            Gen.OneOf(string.Empty, "no-referrer", "same-origin")).Sample(
            static sample => VerifyHead(sample.Item1, sample.Item2, sample.Item3, sample.Item4),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Checks that repeated calls append the same bytes without disturbing prior head content.</summary>
    /// <param name="name">Local stylesheet name.</param>
    /// <param name="enabled">Whether to emit the stylesheet.</param>
    /// <param name="crossorigin">Expected crossorigin value, if present.</param>
    /// <param name="policy">Expected referrer policy, if present.</param>
    /// <returns>True when output matches the local stylesheet model.</returns>
    private static bool VerifyHead(string name, bool enabled, string crossorigin, string policy)
    {
        var url = enabled ? $"/assets/{name}.css?v=fixture" : string.Empty;
        var options = new FontAwesomeOptions(Encoding.UTF8.GetBytes(url), Encoding.UTF8.GetBytes(crossorigin), Encoding.UTF8.GetBytes(policy));
        var plugin = new FontAwesomePlugin(options);
        var head = new ArrayBufferWriter<byte>();
        head.Write(ExistingMarkup);

        plugin.WriteHeadExtra(head);
        plugin.WriteHeadExtra(head);

        var crossoriginAttribute = crossorigin.Length is 0 ? string.Empty : $" crossorigin=\"{crossorigin}\"";
        var policyAttribute = policy.Length is 0 ? string.Empty : $" referrerpolicy=\"{policy}\"";
        var tag = enabled ? $"<link rel=\"stylesheet\" href=\"{url}\"{crossoriginAttribute}{policyAttribute}>\n" : string.Empty;
        return head.WrittenSpan.StartsWith(ExistingMarkup)
            && head.WrittenSpan[ExistingMarkup.Length..].SequenceEqual(Encoding.UTF8.GetBytes(tag + tag));
    }
}
