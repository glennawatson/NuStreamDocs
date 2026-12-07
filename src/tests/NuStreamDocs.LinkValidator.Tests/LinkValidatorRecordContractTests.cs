// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Checks the public record contracts used by LinkValidator.</summary>
public class LinkValidatorRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>A valid input remains valid after a copy rejects a nonpositive worker count; the nested external policy is shared.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CopiesValidateTheirOwnParallelism() =>
        Gen.Select(Gen.Int[1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (workers, strict) = sample;
                    var valid = LinkValidatorOptions.Default with { Parallelism = workers, StrictInternal = strict };
                    valid.Validate();
                    var invalid = valid with { Parallelism = -workers };
                    try
                    {
                        invalid.Validate();
                    }
                    catch (ArgumentOutOfRangeException error)
                    {
                        return error.ParamName == nameof(valid.Parallelism) && valid.Parallelism == workers
                            && valid.StrictInternal == strict && ReferenceEquals(invalid.External, valid.External);
                    }

                    return false;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
