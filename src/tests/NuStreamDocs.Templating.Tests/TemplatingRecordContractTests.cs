// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Templating.Tests;

/// <summary>Checks the public record contracts used by Templating.</summary>
public class TemplatingRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Opening and closing instructions link to each other, and literal offsets slice UTF-8 bytes rather than characters.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SectionInstructionsIdentifyTheirMatchingDelimiterAndUtf8Slices() =>
        Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength]
            .Sample(
                static label =>
                {
                    var body = $"é{label}";
                    var source = Encoding.UTF8.GetBytes($"A{{{{#section}}}}{body}{{{{/section}}}}Z");
                    var instructions = TemplateCompiler.Compile(source);
                    var (op, start, length, closeIndex) = instructions[1];
                    var close = instructions[closeIndex];
                    var literal = instructions[2];
                    return Template.Compile(source).InstructionCount == instructions.Length
                        && op == TemplateOp.SectionOpen && close.Op == TemplateOp.SectionClose && close.JumpTarget == 1
                        && source.AsSpan(start, length).SequenceEqual("section"u8)
                        && source.AsSpan(close.Start, close.Length).SequenceEqual("section"u8)
                        && literal.Op == TemplateOp.Literal && Encoding.UTF8.GetString(source, literal.Start, literal.Length) == body;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
