// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MagicLink.Tests;

/// <summary>Checks autolinking, protected Markdown and configured GitHub references.</summary>
public class MagicLinkFuzzTests
{
    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated label length.</summary>
    private const int LabelLength = 16;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Supported URLs wrap once without absorbing surrounding punctuation or changing protected Markdown.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AutolinksAndProtectedMarkdown() =>
        Gen.Select(
                Gen.String[Gen.Char.AlphaNumeric, 1, LabelLength],
                Gen.OneOf("http://", "https://", "ftp://", "ftps://", "mailto:"),
                Gen.OneOf(".", ",", "!", "?", ")", ";"),
                Gen.OneOf("`", "``"))
            .Sample(
                static sample =>
                {
                    var (text, scheme, punctuation, ticks) = sample;
                    var host = $"{text}.example";
                    var url = scheme == "mailto:" ? $"{scheme}reader@{host}" : $"{scheme}{host}/docs/{text}?q={text}";
                    var protectedMarkdown = $"{ticks}{url}{ticks} [link {url}]({url}) <{url}>\n\n~~~text\n{url}\n~~~\n";
                    var input = $"{url}{punctuation} {protectedMarkdown}";
                    var expected = $"<{url}>{punctuation} {protectedMarkdown}";
                    var options = new MagicLinkOptions();
                    return Rewrite(input, options) == expected && Rewrite(expected, options) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Issue and mention options work independently without changing protected or embedded references.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ConfiguredReferencesPreserveContext() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, LabelLength], Gen.Int[1, int.MaxValue], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (text, issueNumber, useRepo, expandMentions) = sample;
                    var repo = $"owner/{text}";
                    var issue = $"#{issueNumber}";
                    var user = $"user-{text}";
                    var mention = $"@{user}";
                    var options = new MagicLinkOptions { DefaultRepo = useRepo ? Encoding.UTF8.GetBytes(repo) : [], ExpandUserMentions = expandMentions };
                    var untouched = $"a{issue} contact{mention}.example `{mention} {issue}` [label {issue} {mention}](/guide/)";
                    var expectedIssue = useRepo ? $"[{issue}](https://github.com/{repo}/issues/{issueNumber})" : issue;
                    var expectedMention = expandMentions ? $"[{mention}](https://github.com/{user})" : mention;
                    var expected = $"({expectedIssue}) {expectedMention}! {untouched}";
                    return Rewrite($"({issue}) {mention}! {untouched}", options) == expected
                        && Rewrite(expected, options) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Flushes long unchanged runs around real matches without losing false candidates or protected Markdown.</summary>
    /// <param name="cancellationToken">Cancellation for the generated examples.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SparseMatchesPreserveUnchangedRuns(CancellationToken cancellationToken)
    {
        string[] unchanged = ["plain text\n", "http: ftp f mailto: @-name #42a\n", "~~~\nhttp://code.example\n~~~\n",
            "`#2 @name` [http://label.example](/guide/) <http://tag.example>\n", "café 😀\n"];
        Gen.Int[0, unchanged.Length - 1].Array[0, 256].Sample(
            sequence =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = new StringBuilder();
                for (var i = 0; i < sequence.Length; i++)
                {
                    _ = text.Append(unchanged[sequence[i]]);
                }

                var prefix = text.ToString();
                var options = new MagicLinkOptions { DefaultRepo = "owner/repo"u8.ToArray(), ExpandUserMentions = true };
                var source = $"{prefix}https://example.test\n{prefix}@reader #42\n{prefix}";
                var expected = $"{prefix}<https://example.test>\n{prefix}[@reader](https://github.com/reader) [#42](https://github.com/owner/repo/issues/42)\n{prefix}";
                return Rewrite(source, options) == expected;
            },
            seed: Seed,
            iter: Samples,
            threads: 1);
    }

    /// <summary>Runs the public pre-render hook.</summary>
    /// <param name="source">The generated Markdown.</param>
    /// <param name="options">The options to use for GitHub references.</param>
    /// <returns>The resulting Markdown.</returns>
    private static string Rewrite(string source, MagicLinkOptions options)
    {
        var sink = new ArrayBufferWriter<byte>();
        var context = new PagePreRenderContext("guide.md", Encoding.UTF8.GetBytes(source), sink);
        new MagicLinkPlugin(options).PreRender(in context);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
