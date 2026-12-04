// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>Builder-extension tests for <c>AutorefsPlugin</c>.</summary>
public class AutorefsRegistrationTests
{
    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new AutorefsPlugin().Name.SequenceEqual("autorefs"u8)).IsTrue();

    /// <summary>UseAutorefs() registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAutorefsRegisters() =>
        await Assert.That(new DocBuilder().UseAutorefs()).IsTypeOf<DocBuilder>();

    /// <summary>A capacity hint registers on the same builder, and negative capacity is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAutorefsCapacity_RequiresNonnegativeCapacity()
    {
        const int InitialCapacity = 2;
        var builder = new DocBuilder();

        await Assert.That(builder.UseAutorefs(InitialCapacity)).IsSameReferenceAs(builder);
        await Assert.That(static () => new DocBuilder().UseAutorefs(-1)).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>UseAutorefs(registry) registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAutorefsRegistryRegisters() =>
        await Assert.That(new DocBuilder().UseAutorefs(new AutorefsRegistry())).IsTypeOf<DocBuilder>();

    /// <summary>UseAutorefs(registry, logger) registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAutorefsRegistryLoggerRegisters() =>
        await Assert.That(new DocBuilder().UseAutorefs(new(), NullLogger.Instance)).IsTypeOf<DocBuilder>();
}
