// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;

namespace NuStreamDocs.Macros.Tests;

/// <summary>Tests for the <see cref="DocBuilderMacrosExtensions"/> helpers.</summary>
public class DocBuilderMacrosExtensionsTests
{
    /// <summary>UseMacros(options) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseMacros_with_options_registers_plugin()
    {
        DocBuilder builder = new();
        var result = builder.UseMacros(MacrosOptions.Default);
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>UseMacros(configure) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseMacros_with_configure_registers_plugin()
    {
        DocBuilder builder = new();
        var result = builder.UseMacros(static opt => opt);
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>Configuration with a diagnostic logger registers the customized plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseMacros_with_configure_and_logger_registers_plugin()
    {
        DocBuilder builder = new();
        var result = builder.UseMacros(static options => options with { WarnOnMissing = true }, NullLogger.Instance);
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>UseMacros() registers the plugin with default options.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseMacros_default_registers_plugin()
    {
        DocBuilder builder = new();
        var result = builder.UseMacros();
        await Assert.That(result).IsSameReferenceAs(builder);
    }
}
