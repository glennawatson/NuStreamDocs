// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Diagnostics.Tracing.Etlx;
using NuStreamDocs.AllocReport;

namespace NuStreamDocs.TraceReports.Tests;

/// <summary>Tests accounting for sampled allocation bytes.</summary>
public class AllocationSamplesTests
{
    /// <summary>Uses the legacy weight and records an unknown type when the event lacks modern metadata.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AddAllocation_LegacyEvent_PreservesWeightWithoutTypeName()
    {
        const int LegacyWeight = 64;
        AllocationSamples samples = new();

        Program.AddAllocation(samples, default, CallStackIndex.Invalid, 0, LegacyWeight);

        await Assert.That(samples.ByStack[("<unknown>", CallStackIndex.Invalid)].Bytes).IsEqualTo(LegacyWeight);
        await Assert.That(samples.TotalBytes).IsEqualTo(LegacyWeight);
    }

    /// <summary>Groups samples only when both the sampled type and the trace stack ID match.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Add_MixedTypesAndStacks_UsesBothKeys()
    {
        const string TextType = "System.String";
        const string ArrayType = "System.Byte[]";
        const CallStackIndex FirstStack = (CallStackIndex)1;
        const CallStackIndex SecondStack = (CallStackIndex)2;
        const int FirstTextBytes = 8;
        const int ArrayBytes = 16;
        const int SecondTextBytes = 32;
        const int RepeatedTextBytes = 64;
        const int SampleCount = 4;
        const int PairCount = 3;
        const int RepeatedStackSamples = 2;
        AllocationSamples samples = new();
        samples.Add(TextType, FirstStack, FirstTextBytes);
        samples.Add(ArrayType, FirstStack, ArrayBytes);
        samples.Add(TextType, SecondStack, SecondTextBytes);
        samples.Add(TextType, FirstStack, RepeatedTextBytes);

        await Assert.That(samples.TotalSamples).IsEqualTo(SampleCount);
        await Assert.That(samples.TotalBytes).IsEqualTo(FirstTextBytes + ArrayBytes + SecondTextBytes + RepeatedTextBytes);
        await Assert.That(samples.ByStack.Count).IsEqualTo(PairCount);
        await Assert.That(samples.ByStack[(TextType, FirstStack)].Samples).IsEqualTo(RepeatedStackSamples);
        await Assert.That(samples.ByStack[(TextType, FirstStack)].Bytes).IsEqualTo(FirstTextBytes + RepeatedTextBytes);
        await Assert.That(samples.ByStack[(ArrayType, FirstStack)].Bytes).IsEqualTo(ArrayBytes);
        await Assert.That(samples.ByStack[(TextType, SecondStack)].Bytes).IsEqualTo(SecondTextBytes);
        await Assert.That(samples.ByType[TextType].Bytes).IsEqualTo(FirstTextBytes + SecondTextBytes + RepeatedTextBytes);
        await Assert.That(samples.UnattributedSamples).IsEqualTo(0);
    }

    /// <summary>Counts missing stacks without mixing them with real stacks or with other allocated types.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Add_MissingStacks_AccountsForUnattributedSamples()
    {
        const string TextType = "System.String";
        const string ArrayType = "System.Byte[]";
        const int MissingTextBytes = 32;
        const int MissingArrayBytes = 64;
        const int AttributedTextBytes = 8;
        const int SampleCount = 3;
        const int MissingStackSamples = 2;
        AllocationSamples samples = new();
        samples.Add(TextType, CallStackIndex.Invalid, MissingTextBytes);
        samples.Add(ArrayType, CallStackIndex.Invalid, MissingArrayBytes);
        samples.Add(TextType, (CallStackIndex)1, AttributedTextBytes);

        await Assert.That(samples.TotalSamples).IsEqualTo(SampleCount);
        await Assert.That(samples.TotalBytes).IsEqualTo(MissingTextBytes + MissingArrayBytes + AttributedTextBytes);
        await Assert.That(samples.UnattributedSamples).IsEqualTo(MissingStackSamples);
        await Assert.That(samples.UnattributedBytes).IsEqualTo(MissingTextBytes + MissingArrayBytes);
        await Assert.That(samples.ByStack[(TextType, CallStackIndex.Invalid)].Bytes).IsEqualTo(MissingTextBytes);
        await Assert.That(samples.ByStack[(ArrayType, CallStackIndex.Invalid)].Bytes).IsEqualTo(MissingArrayBytes);
    }
}
