// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Icons.Material.Tests;

/// <summary>Checks that Material icon options select the right stylesheet and preserve URL ownership.</summary>
public sealed class MaterialIconsFuzzTests
{
    /// <summary>Replay seed for stylesheet properties.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of generated option sets.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated stylesheet name length.</summary>
    private const int MaxName = 18;

    /// <summary>Unrecognized style value used to exercise the default family.</summary>
    private const int UnrecognizedStyle = 99;

    /// <summary>Google stylesheet origin.</summary>
    private const string FontsOrigin = "https://fonts.googleapis.com";

    /// <summary>Common path prefix for symbol families.</summary>
    private const string SymbolFamily = $"{FontsOrigin}/css2?family=Material+Symbols+";

    /// <summary>Expected hints before remote stylesheets when preconnect is enabled.</summary>
    private const string PreconnectLinks = $"<link rel=\"preconnect\" href=\"{FontsOrigin}\">\n<link rel=\"preconnect\" href=\"https://fonts.gstatic.com\" crossorigin>\n";

    /// <summary>Models built-in and site-local URLs, preconnect ordering, and ownership of returned byte arrays.</summary>
    [Test]
    public void StylesheetOptionsSelectTheExactHeadAndPreserveUrlOwnership()
    {
        var styles = Gen.OneOf(
            MaterialIconStyle.Classic,
            MaterialIconStyle.SymbolsOutlined,
            MaterialIconStyle.SymbolsRounded,
            MaterialIconStyle.SymbolsSharp,
            (MaterialIconStyle)UnrecognizedStyle);
        Gen.Select(styles, Gen.Bool, Gen.Bool, Gen.String[Gen.Char.AlphaNumeric, 1, MaxName]).Sample(
            static sample => VerifyHead(sample.Item1, sample.Item2, sample.Item3, sample.Item4),
            seed: Seed,
            iter: Samples,
            threads: 1);
    }

    /// <summary>Checks that generated options produce the expected stylesheet and only the requested hints.</summary>
    /// <param name="style">Selected built-in family.</param>
    /// <param name="useLocal">Whether to use a site-local override.</param>
    /// <param name="preconnect">Whether to request preconnect hints.</param>
    /// <param name="name">Local stylesheet name.</param>
    /// <returns>True when options and plugin output agree with the model.</returns>
    private static bool VerifyHead(MaterialIconStyle style, bool useLocal, bool preconnect, string name)
    {
        var local = $"/assets/{name}.css?v=fixture";
        var url = useLocal ? local : style switch
        {
            MaterialIconStyle.Classic => $"{FontsOrigin}/icon?family=Material+Icons",
            MaterialIconStyle.SymbolsRounded => $"{SymbolFamily}Rounded",
            MaterialIconStyle.SymbolsSharp => $"{SymbolFamily}Sharp",
            _ => $"{SymbolFamily}Outlined"
        };
        var overrideBytes = useLocal ? Encoding.UTF8.GetBytes(local) : [];
        var options = new MaterialIconsOptions(style, overrideBytes, preconnect);
        var resolved = options.ResolveStylesheetUrl();
        if (!resolved.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(url)) || useLocal != ReferenceEquals(resolved, overrideBytes))
        {
            return false;
        }

        if (!useLocal)
        {
            // A caller may change the returned array without changing later rendering.
            resolved.AsSpan().Clear();
        }

        var hints = !useLocal && preconnect ? PreconnectLinks : string.Empty;
        var expected = $"{hints}<link rel=\"stylesheet\" href=\"{url}\">\n";
        var head = new ArrayBufferWriter<byte>();
        new MaterialIconsPlugin(options).WriteHeadExtra(head);
        return head.WrittenSpan.SequenceEqual(Encoding.UTF8.GetBytes(expected));
    }
}
