// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;

namespace NuStreamDocs.Toc.Tests;

/// <summary>Builder-extension tests for <c>TocPlugin</c>.</summary>
public class TocRegistrationTests
{
    /// <summary>A build preserves a heading's authored HTML and substitutes its full visible title in the TOC.</summary>
    /// <param name="tag">Original spelling of the authored heading.</param>
    /// <param name="cancellationToken">Cancels the build and file operations.</param>
    /// <returns>The output checks.</returns>
    [Test]
    [Arguments("H2")]
    [Arguments("h2")]
    public async Task AuthoredHtmlKeepsItsRealHeadingBoundaries(string tag, CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var input = root.CreateSubdirectory("docs");
            var output = root.CreateSubdirectory("site");
            const string Inner = "Real <span title='not </H2>'>section</span><!-- not </H2> -->";
            var source = $"<aside><!--@@toc@@--></aside>\n\n<{tag}>{Inner}</{tag}>";
            await File.WriteAllTextAsync(Path.Combine(input.FullName, "index.md"), source, cancellationToken);
            _ = await new DocBuilder().WithInput(input.FullName).WithOutput(output.FullName).UseToc().BuildAsync(cancellationToken);
            var html = await File.ReadAllTextAsync(Path.Combine(output.FullName, "index.html"), cancellationToken);
            await Assert.That(html).Contains("href=\"#real-section\">Real section</a>");
            await Assert.That(html).Contains($"<{tag} id=\"real-section\">{Inner}<a class=\"headerlink\"");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>UseToc() registers the plugin with defaults.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseTocRegisters() =>
        await Assert.That(new DocBuilder().UseToc()).IsTypeOf<DocBuilder>();

    /// <summary>UseToc(options) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseTocOptionsRegisters() =>
        await Assert.That(new DocBuilder().UseToc(TocOptions.Default)).IsTypeOf<DocBuilder>();

    /// <summary>UseToc(options, logger) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseTocOptionsLoggerRegisters() =>
        await Assert.That(new DocBuilder().UseToc(TocOptions.Default, NullLogger.Instance)).IsTypeOf<DocBuilder>();
}
