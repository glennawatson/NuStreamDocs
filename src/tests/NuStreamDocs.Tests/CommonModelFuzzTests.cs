// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Checks that common path and byte models preserve caller data across their transformations.</summary>
public class CommonModelFuzzTests
{
    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 256;

    /// <summary>Maximum generated component length.</summary>
    private const int NameLength = 24;

    /// <summary>Every required fragment rejects null instead of silently becoming an empty span.</summary>
    [Test]
    public void StringCompositionRejectsMissingFragments()
    {
        const int TwoParts = 2;
        const int ThreeParts = 3;
        const int FourParts = 4;
        const int MaximumParts = 5;
        var fragments = new string[MaximumParts];
        for (var count = TwoParts; count <= MaximumParts; count++)
        {
            for (var missing = 0; missing < count; missing++)
            {
                Array.Fill(fragments, string.Empty);
                fragments[missing] = null!;
                _ = Assert.Throws<NullReferenceException>(() => GC.KeepAlive(count switch
                {
                    TwoParts => StringCompose.Concat(fragments[0], fragments[1]),
                    ThreeParts => StringCompose.Concat(fragments[0], fragments[1], fragments[2]),
                    FourParts => StringCompose.Concat(fragments[0], fragments[1], fragments[2], fragments[3]),
                    _ => StringCompose.Concat(fragments[0], fragments[1], fragments[2], fragments[3], fragments[4]),
                }));
            }
        }
    }

    /// <summary>Two to five fragments preserve every character and never return a caller's nonempty fragment.</summary>
    [Test]
    public void StringCompositionPreservesFragmentsAndOwnsItsResult()
    {
        var fragment = Gen.String[Gen.Char, 0, NameLength];
        Gen.Select(fragment, fragment, fragment, fragment, fragment).Sample(
            static sample =>
            {
                var (a, b, c, d, e) = sample;
                var two = StringCompose.Concat(a, b);
                var three = StringCompose.Concat(a, b, c);
                var four = StringCompose.Concat(a, b, c, d);
                var five = StringCompose.Concat(a, b, c, d, e);
                return two == $"{a}{b}" && three == $"{a}{b}{c}" && four == $"{a}{b}{c}{d}" && five == $"{a}{b}{c}{d}{e}"
                    && (a.Length == 0 || (!ReferenceEquals(StringCompose.Concat(a, string.Empty), a)
                        && !ReferenceEquals(StringCompose.Concat(string.Empty, a, string.Empty), a)
                        && !ReferenceEquals(StringCompose.Concat(string.Empty, string.Empty, a, string.Empty), a)
                        && !ReferenceEquals(StringCompose.Concat(string.Empty, string.Empty, string.Empty, a, string.Empty), a)));
            },
            iter: Samples);
    }

    /// <summary>Relative paths preserve the component order and use forward slashes on every platform.</summary>
    [Test]
    public void RelativeFilesPreserveNamesAndDirectoryOrder()
    {
        const int MaximumDirectories = 8;
        var name = Gen.String[Gen.Char['α', 'ω'], 1, NameLength];
        Gen.Select(name.Array[1, MaximumDirectories], name)
            .Sample(
                static sample =>
                {
                    var (directories, fileName) = sample;
                    DirectoryPath root = Path.GetTempPath();
                    var directory = root;
                    foreach (var segment in directories)
                    {
                        directory /= segment;
                    }

                    var file = directory.File($"{fileName}.md");
                    var relativeDirectory = string.Join('/', directories);
                    return root.Relative(directory).Value == relativeDirectory
                        && root.Relative(file).Value == $"{relativeDirectory}/{fileName}.md"
                        && file.Directory == directory
                        && file.WithExtension(".html").FileName == $"{fileName}.html";
                },
                iter: Samples);
    }

    /// <summary>URL detection uses only the prefix, while wrappers preserve the input spelling without normalization.</summary>
    [Test]
    public void UrlAndPatternValuesRoundTrip()
    {
        var name = Gen.String[Gen.Char['α', 'ω'], 1, NameLength];
        var location = Gen.OneOf<(string Prefix, bool Absolute)>(
            ("HTTP://example.test/", true),
            ("HtTpS://example.test/", true),
            ("//example.test/", true),
            ("ftp://example.test/", false),
            ("/docs/", false),
            (string.Empty, false));
        Gen.Select(name, location)
            .Sample(
                static sample =>
                {
                    var (word, (prefix, absolute)) = sample;
                    var urlText = $"{prefix}{word}?ref=//manual#top";
                    var url = UrlPath.FromString(urlText);
                    var segmentText = $"docs/{word}";
                    var globText = $"{segmentText}/**/*.md";

                    return url.IsAbsolute == absolute
                        && url.AsSpan().SequenceEqual(urlText)
                        && PathSegment.ToStringValue(PathSegment.FromString(segmentText)) == segmentText
                        && GlobPattern.ToStringValue(GlobPattern.FromString(globText)) == globText;
                },
                iter: Samples);
    }

    /// <summary>Byte ranges and alternate dictionary lookup agree on content rather than buffer identity or offsets.</summary>
    [Test]
    public void SlicedKeysUseTheSameContentAsOwnedKeys()
    {
        const int MaximumLength = 64;
        var bytes = Gen.Byte.Array[0, MaximumLength];
        Gen.Select(bytes, bytes, bytes)
            .Sample(
                static sample =>
                {
                    var (prefix, key, suffix) = sample;
                    byte[] source = [.. prefix, .. key, .. suffix];
                    ByteRange range = new(prefix.Length, key.Length);
                    var slice = range.AsSpan(source);
                    var comparer = ByteArrayComparer.Instance;
                    HashSet<byte[]> index = [with(comparer), key];
                    var lookup = index.GetAlternateLookup<ReadOnlySpan<byte>>();
                    return slice.SequenceEqual(key)
                        && range.IsEmpty == (key.Length == 0)
                        && lookup.Contains(slice)
                        && comparer.GetHashCode(slice) == comparer.GetHashCode(key);
                },
                iter: Samples);
    }

    /// <summary>Byte and array concatenation preserve order and reuse an unchanged input when allowed.</summary>
    [Test]
    public void ArrayCompositionPreservesEveryByte()
    {
        const int MaximumLength = 64;
        var bytes = Gen.Byte.Array[0, MaximumLength];
        Gen.Select(bytes, bytes, Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (first, second, emptyFirst, emptySecond) = sample;
                    var head = emptyFirst ? [] : first;
                    var tail = emptySecond ? [] : second;
                    var joined = ArrayJoiner.Concat(head, tail);
                    byte[] expected = [.. head, .. tail];

                    return joined.AsSpan().SequenceEqual(expected)
                        && (head.Length != 0 || ReferenceEquals(joined, tail))
                        && (head.Length == 0 || tail.Length != 0 || ReferenceEquals(joined, head))
                        && Utf8Concat.Concat(head, tail, []).AsSpan().SequenceEqual(expected)
                        && Utf8Concat.Concat(head, [], tail, []).AsSpan().SequenceEqual(expected);
                },
                iter: Samples);
    }

    /// <summary>Preserves every existing relationship token and adds missing tokens without case-variant duplicates.</summary>
    [Test]
    public void RelationshipTokensAreNotTruncated()
    {
        const int MaximumTokens = 48;
        const int DistinctTokens = 40;
        var tokens = Gen.Int[0, DistinctTokens].Array[0, MaximumTokens];
        Gen.Select(tokens, tokens)
            .Sample(
                static sample =>
                {
                    var (existingIds, extraIds) = sample;
                    var existing = Array.ConvertAll(existingIds, static id => string.Create(CultureInfo.InvariantCulture, $"key-{id}"));
                    var extra = Array.ConvertAll(extraIds, static id => string.Create(CultureInfo.InvariantCulture, $"KEY-{id}"));
                    List<string> expected = [.. existing];
                    HashSet<string> seen = [with(StringComparer.OrdinalIgnoreCase), .. existing];
                    foreach (var token in extra)
                    {
                        if (seen.Add(token))
                        {
                            expected.Add(token);
                        }
                    }

                    ArrayBufferWriter<byte> output = new();
                    RelTokenMerger.MergeInto(
                        Encoding.UTF8.GetBytes(string.Join("  ", existing)),
                        Encoding.UTF8.GetBytes(string.Join('\t', extra)),
                        output);
                    return Encoding.UTF8.GetString(output.WrittenSpan) == string.Join(' ', expected);
                },
                iter: Samples);
    }

    /// <summary>Recognizes a quoted attribute without matching attribute-shaped text inside other values.</summary>
    [Test]
    public void QuotedLinkAttributesDoNotShadowActualAttributes()
    {
        var segment = Gen.String[Gen.Char['α', 'ω'], 1, NameLength];
        Gen.Select(segment, segment, Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (ignored, actual, doubleQuoted, upperCase) = sample;
                    var quote = doubleQuoted ? '"' : '\'';
                    var innerQuote = doubleQuoted ? '\'' : '"';
                    var spacing = doubleQuoted ? '\t' : '\f';
                    var actualName = upperCase ? "HREF" : "href";
                    var otherAttributes = $" title={quote}ref href={innerQuote}{ignored}{innerQuote}{quote} data-href={quote}{ignored}{quote}";
                    var attributes = Encoding.UTF8.GetBytes($"{otherAttributes}{spacing}{actualName}{spacing}={spacing}{quote}{actual}{quote}");
                    var result = AnchorAttributeFinder.Find(attributes, "href"u8);
                    var unrelated = AnchorAttributeFinder.Find(Encoding.UTF8.GetBytes(otherAttributes), "href"u8);

                    return !unrelated.Found
                        && result.Found
                        && result.Start == Encoding.UTF8.GetByteCount(otherAttributes) + 1
                        && Encoding.UTF8.GetString(attributes.AsSpan(result.ValueStart..result.ValueEnd)) == actual;
                },
                iter: Samples);
    }

    /// <summary>Rejects incomplete attributes and names inside unterminated values.</summary>
    /// <param name="attributes">Tag body fragment with no valid quoted link.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(" href")]
    [Arguments(" href?")]
    [Arguments(" href = ")]
    [Arguments(" href = bare")]
    [Arguments(" href = 'unclosed")]
    [Arguments(" data-note = 'unclosed href=\"nested\"")]
    public async Task IncompleteLinkAttributeIsNotReported(string attributes) =>
        await Assert.That(AnchorAttributeFinder.Find(Encoding.UTF8.GetBytes(attributes), "href"u8).Found).IsFalse();

    /// <summary>Heading offsets and IDs skip delimiters and attribute-like text inside quoted values.</summary>
    [Test]
    public void HeadingScannerIgnoresQuotedDelimiters()
    {
        const int HighestHeading = 6;
        var text = Gen.String[Gen.Char['α', 'ω'], 1, NameLength];
        Gen.Select(text, text, Gen.Int[1, HighestHeading], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (prefix, id, level, uppercaseHeading) = sample;
                    var tag = string.Create(
                        CultureInfo.InvariantCulture,
                        $"<{(uppercaseHeading ? 'H' : 'h')}{level} title='other id=\"decoy\">value' id=\"{id}\">");
                    var source = Encoding.UTF8.GetBytes($"{prefix}{tag}Content");
                    var found = Utf8HtmlScanner.TryFindNextHeadingOpen(source, 0, out var start, out var end, out var actualLevel);
                    if (!found || start != Encoding.UTF8.GetByteCount(prefix) || actualLevel != level || end - start != Encoding.UTF8.GetByteCount(tag))
                    {
                        return false;
                    }

                    var opening = source.AsSpan(start..end);
                    var (idStart, idLength) = Utf8HtmlScanner.FindAttributeValue(opening, "id"u8);
                    return idStart >= 0 && Encoding.UTF8.GetString(opening.Slice(idStart, idLength)) == id;
                },
                iter: Samples);
    }
}
