// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.MarkdownExtensions.Snippets;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Checks ordered snippet resolution and preservation of unsupported directives.</summary>
public class SnippetsRewriterTests
{
    /// <summary>Valid nested includes resolve through the configured roots in order.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_NestedIncludesAndOrderedRoots_UsesFirstAvailableFile(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var first = directory.CreateSubdirectory("first").FullName;
            var second = directory.CreateSubdirectory("second").FullName;
            await File.WriteAllTextAsync(Path.Combine(first, "leaf.md"), "selected\r\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(second, "leaf.md"), "not selected\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(second, "parent.md"), "--8<-- \"leaf.md\"\n", cancellationToken);

            var output = Rewrite("before\n  --8<-- \"parent.md\" \r\nafter\n", [first, second]);

            await Assert.That(output).IsEqualTo("before\nselected\r\nafter\n");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Unresolved or malformed snippet directives remain literal.</summary>
    /// <param name="source">Source with an incomplete or missing include.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("--8<--")]
    [Arguments("--8<-- file.md\"\r\n")]
    [Arguments("--8<-- \"file.md\n")]
    [Arguments("--8<-- \"\"\n")]
    [Arguments("--8<-- \"missing.md\"\n")]
    public async Task Rewrite_MissingOrMalformedInclude_PreservesInput(string source)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            await Assert.That(Rewrite(source, [directory.FullName])).IsEqualTo(source);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>A recursion cycle stops at the depth limit and leaves the remaining directive visible.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_RecursiveInclude_StopsAtDepthLimit(CancellationToken cancellationToken)
    {
        const int MaxDepth = 10;
        const string Directive = "--8<-- \"cycle.md\"\n";
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "cycle.md"), $"body\n{Directive}", cancellationToken);

            var output = Rewrite(Directive, [directory.FullName]);

            await Assert.That(output).EndsWith(Directive);
            await Assert.That(output.Split("body\n").Length - 1).IsEqualTo(MaxDepth);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Expands snippets into a caller-owned page writer.</summary>
    /// <param name="source">Page source.</param>
    /// <param name="roots">Directories searched for snippets.</param>
    /// <returns>The rewritten Markdown text.</returns>
    private static string Rewrite(string source, DirectoryPath[] roots)
    {
        ArrayBufferWriter<byte> output = new();
        SnippetsRewriter.Rewrite(Encoding.UTF8.GetBytes(source), output, roots);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
