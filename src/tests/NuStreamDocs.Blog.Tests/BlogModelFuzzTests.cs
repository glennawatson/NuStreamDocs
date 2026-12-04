// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using CsCheck;
using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Checks randomized frontmatter, filenames, and archive slugs against their expected output.</summary>
public class BlogModelFuzzTests
{
    /// <summary>Sample count for each pure byte or path property.</summary>
    private const int Samples = 256;

    /// <summary>Generated frontmatter preserves model fields and the exact start of the body.</summary>
    /// <param name="cancellationToken">Cancellation for generating frontmatter fixtures.</param>
    [Test]
    public void FrontmatterFieldsAndBody(CancellationToken cancellationToken)
    {
        const int FieldCount = 4;
        const int WordLimit = 24;
        const int QuoteStyles = 3;
        const int TagFields = 2;
        var word = Gen.String[Gen.Char.AlphaNumeric, 1, WordLimit];
        Gen.Select(word.Array[FieldCount], word.Array[0, FieldCount], Gen.Int[0, DateOnly.MaxValue.DayNumber], Gen.Bool, Gen.Bool)
            .Sample(
                sample =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (fields, tags, dayNumber, isBlog, windowsLines) = sample;
                    var newline = windowsLines ? "\r\n" : "\n";
                    var date = DateOnly.FromDayNumber(dayNumber);
                    var quote = (dayNumber % QuoteStyles) switch { 0 => string.Empty, 1 => "'", _ => "\"" };
                    var tagSplit = tags.Length / TagFields;
                    var header = string.Join(
                        newline,
                        "---",
                        $"Title: {quote}{fields[0]}{quote}",
                        $"Lead: {quote}{fields[1]}{quote}",
                        $"Description: {quote}{fields[2]}{quote}",
                        $"Author: {quote}{fields[^1]}{quote}",
                        $"Tags: , {string.Join(", ", tags[..tagSplit])}, ",
                        $"Published: {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
                        $"tAgS: {string.Join(", , ", tags[tagSplit..])}",
                        $"IsBlog: {isBlog}",
                        "---",
                        string.Empty);
                    var markdown = Encoding.UTF8.GetBytes($"{header}Body");
                    var result = WyamFrontmatterReader.Parse(markdown);

                    return Encoding.UTF8.GetString(result.Title) == fields[0]
                        && Encoding.UTF8.GetString(result.Lead) == fields[1]
                        && Encoding.UTF8.GetString(result.Description) == fields[2]
                        && Encoding.UTF8.GetString(result.Author) == fields[^1]
                        && Array.ConvertAll(result.Tags, Encoding.UTF8.GetString).AsSpan().SequenceEqual(tags)
                        && result.Published == date
                        && result.IsBlog == isBlog
                        && result.BodyStartOffset == Encoding.UTF8.GetByteCount(header)
                        && markdown.AsSpan(result.BodyStartOffset).SequenceEqual("Body"u8);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
    }

    /// <summary>Navigation lists preserve Unicode filenames and the caller-supplied post order.</summary>
    [Test]
    public void NavigationListMatchesOrderedFileNames()
    {
        const int MaximumNameLength = 16;
        const int MaximumPosts = 20;
        Gen.String[Gen.Char['α', 'ω'], 1, MaximumNameLength].Array[0, MaximumPosts]
            .Sample(
                static names =>
                {
                    var posts = new BlogPost[names.Length];
                    StringBuilder expected = new("nav:\n  - index.md\n");
                    for (var i = 0; i < names.Length; i++)
                    {
                        var separator = (i & 1) is 0 ? '/' : '\\';
                        posts[i] = new($"archive{separator}{names[i]}.md", [], [], [], [], [], [], default, [], []);
                        _ = expected.Append("  - ").Append(names[i]).Append(".md\n");
                    }

                    return Encoding.UTF8.GetString(BlogPagesFileEmitter.Render(posts)) == expected.ToString();
                },
                iter: Samples);
    }

    /// <summary>Archive names match the documented ASCII rule for any byte sequence.</summary>
    [Test]
    public void SlugMatchesAsciiReference()
    {
        const int MaximumInputLength = 128;
        Gen.Byte.Array[0, MaximumInputLength].Sample(
            static bytes =>
            {
                List<byte> expected = [];
                for (var i = 0; i < bytes.Length; i++)
                {
                    var character = (char)bytes[i];
                    if (character is ' ' or '/' or '-' or '_')
                    {
                        expected.Add(character is '_' ? (byte)'_' : (byte)'-');
                    }
                    else if (char.IsAsciiLetterOrDigit(character))
                    {
                        expected.Add((byte)char.ToLowerInvariant(character));
                    }
                }

                var slug = BlogSlugifier.Slugify(bytes, "tag"u8);
                return expected.Count == 0 ? slug.AsSpan().SequenceEqual("tag"u8) : slug.AsSpan().SequenceEqual(expected.ToArray());
            },
            iter: Samples);
    }
}
