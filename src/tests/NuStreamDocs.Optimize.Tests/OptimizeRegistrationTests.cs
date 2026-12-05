// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Optimize.Tests;

/// <summary>Builder-extension tests for the optimize plugins.</summary>
public class OptimizeRegistrationTests
{
    /// <summary>UseOptimize() registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseOptimizeRegisters() =>
        await Assert.That(new DocBuilder().UseOptimize()).IsTypeOf<DocBuilder>();

    /// <summary>UseOptimize(options) registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseOptimizeOptionsRegisters() =>
        await Assert.That(new DocBuilder().UseOptimize(OptimizeOptions.Default)).IsTypeOf<DocBuilder>();

    /// <summary>UseOptimize(options, logger) registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseOptimizeLoggerRegisters() =>
        await Assert.That(new DocBuilder().UseOptimize(OptimizeOptions.Default, NullLogger.Instance))
            .IsTypeOf<DocBuilder>();

    /// <summary>UseHtmlMinify() registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseHtmlMinifyRegisters() =>
        await Assert.That(new DocBuilder().UseHtmlMinify()).IsTypeOf<DocBuilder>();

    /// <summary>UseHtmlMinify(options) registers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseHtmlMinifyOptionsRegisters() =>
        await Assert.That(new DocBuilder().UseHtmlMinify(HtmlMinifyOptions.Default)).IsTypeOf<DocBuilder>();

    /// <summary>Both asset minifier overloads register on and return the same builder.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAssetMinify_ReturnsSameBuilder()
    {
        var defaults = new DocBuilder();
        var withLogger = new DocBuilder();

        await Assert.That(defaults.UseAssetMinify()).IsSameReferenceAs(defaults);
        await Assert.That(withLogger.UseAssetMinify(NullLogger.Instance)).IsSameReferenceAs(withLogger);
    }

    /// <summary>HtmlMinifyPlugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HtmlMinifyPluginName() =>
        await Assert.That(new HtmlMinifyPlugin().Name.SequenceEqual("html-minify"u8)).IsTrue();

    /// <summary>HtmlMinifyPlugin minifies HTML in the post-resolve hook.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HtmlMinifyRewrite()
    {
        ArrayBufferWriter<byte> output = new();
        PagePostResolveContext ctx = new("p.md", "<p>   spaces   </p>"u8, output);
        IPagePostResolvePlugin postResolve = new HtmlMinifyPlugin();
        postResolve.Rewrite(in ctx);
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).DoesNotContain("   spaces   ");
    }
}
