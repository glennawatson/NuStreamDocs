// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Checks the fast Markdown heading scan used to find page labels.</summary>
public class MarkdownH1ScannerTests
{
    /// <summary>The returned label is from the first H1 outside skipped content.</summary>
    /// <param name="source">Markdown document.</param>
    /// <param name="expected">Expected inline text, or empty when there is no H1.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("#\n## Not H1\n#Not H1\n# ##\n    # Code", "")]
    [Arguments("   #\tCode#", "Code#")]
    [Arguments("# Café ##\n# Later", "Café")]
    [Arguments("\uFEFF# Page", "Page")]
    [Arguments("---\r\n# Metadata\r\n---\r\n# Body", "Body")]
    [Arguments("First\r\n   ===\t \r\n# Later", "First")]
    [Arguments("First\n= = =\n# Actual", "Actual")]
    [Arguments("First\n==\t=\n# Actual", "Actual")]
    [Arguments("First\n===x\n\n===\n# Actual", "Actual")]
    [Arguments("First\n    ===\n# Actual", "Actual")]
    [Arguments("``text\n# Actual", "Actual")]
    [Arguments("```invalid`info\n# Actual", "Actual")]
    [Arguments("~~~valid~info\n# Hidden\n~~~\n# Actual", "Actual")]
    [Arguments("````lang\na\n```\n# Short\n~~~~\n# Wrong marker\n```` not a closer\n# Trailing text\n````` \n# Actual", "Actual")]
    [Arguments("~~~lang\n# Hidden", "")]
    [Arguments("First\n~~~\n~~~\n===\n# Actual", "Actual")]
    public async Task FindsFirstVisibleHeading(string source, string expected) =>
        await Assert.That(Read(source)).IsEqualTo(expected);

    /// <summary>A matching fence hides all contained headings regardless of marker, length, and newline.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FindsLabelAfterGeneratedFence() =>
        Gen.Select(Gen.Bool, Gen.Int[3, 12], Gen.Int[0, 3], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (useTilde, markerCount, indentCount, useCrLf, useSetext) = sample;
                    var fence = new string(useTilde ? '~' : '`', markerCount);
                    var indent = new string(' ', indentCount);
                    var separator = useCrLf ? "\r\n" : "\n";
                    var heading = useSetext ? $"Résumé {markerCount}{separator}===" : $"# Résumé {markerCount} ###";
                    var source = string.Join(separator, $"{indent}{fence}lang", "# Hidden", "Text", "===", $"{indent}{fence} ", heading);

                    return Read(source) == $"Résumé {markerCount}";
                },
                iter: 256);

    /// <summary>Reads a heading label from UTF-8 Markdown bytes.</summary>
    /// <param name="source">Markdown document.</param>
    /// <returns>Heading label.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Read(string source) => Encoding.UTF8.GetString(MarkdownH1Scanner.FindFirst(Encoding.UTF8.GetBytes(source)));
}
