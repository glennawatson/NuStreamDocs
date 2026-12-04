// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using NuStreamDocs.Common;

namespace NuStreamDocs.Blog.Common;

/// <summary>Walks a flat directory of <c>YYYY-MM-DD-slug.md</c> blog posts and returns the parsed metadata.</summary>
public static class BlogPostScanner
{
    /// <summary>First pool capacity for a scan that exceeds its inline storage.</summary>
    private const int InitialRentedPosts = 64;

    /// <summary>The expected filename date prefix length: <c>YYYY-MM-DD-</c>.</summary>
    private const int DatePrefixLength = 11;

    /// <summary>Index of the year/month separator inside <c>YYYY-MM-DD</c>.</summary>
    private const int YearMonthSeparatorIndex = 4;

    /// <summary>Index of the month/day separator inside <c>YYYY-MM-DD</c>.</summary>
    private const int MonthDaySeparatorIndex = 7;

    /// <summary>Index of the trailing hyphen between the date and the slug.</summary>
    private const int DateSlugSeparatorIndex = 10;

    /// <summary>Length of the <c>YYYY-MM-DD</c> date itself, excluding the trailing hyphen.</summary>
    private const int DateLength = 10;

    /// <summary>Space for a typical post header and excerpt, before renting a larger window.</summary>
    private const int InitialReadSize = 2 * 1024;

    /// <summary>Geometric growth for a full scan buffer.</summary>
    private const long BufferGrowthFactor = 2;

    /// <summary>Scans <paramref name="postsRoot"/> for Wyam-style blog posts.</summary>
    /// <param name="postsRoot">Absolute path to the directory holding the post files.</param>
    /// <param name="docsRoot">Absolute path to the docs root (used for the post's relative path).</param>
    /// <returns>Parsed posts, ordered by publish date descending.</returns>
    public static BlogPost[] Scan(in DirectoryPath postsRoot, in DirectoryPath docsRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(postsRoot.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(docsRoot.Value);
        if (!postsRoot.Exists())
        {
            return [];
        }

        InlineArray16<BlogPost> initial = default;
        Span<BlogPost> posts = initial;
        BlogPost[]? rented = null;
        var count = 0;
        try
        {
            foreach (var path in postsRoot.EnumerateFiles("*.md", SearchOption.TopDirectoryOnly))
            {
                var post = TryReadPost(path, docsRoot);
                if (post is null)
                {
                    continue;
                }

                if (count == posts.Length)
                {
                    var expanded = ArrayPool<BlogPost>.Shared.Rent(Math.Max(InitialRentedPosts, GetExpandedCapacity(count)));
                    posts.CopyTo(expanded);
                    if (rented is not null)
                    {
                        ArrayPool<BlogPost>.Shared.Return(rented, clearArray: true);
                    }

                    rented = expanded;
                    posts = rented;
                }

                posts[count] = post;
                count++;
            }

            var result = posts[..count].ToArray();
            Array.Sort(result, static (left, right) => right.Published.CompareTo(left.Published));
            return result;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<BlogPost>.Shared.Return(rented, clearArray: true);
            }
        }
    }

    /// <summary>Reads the header and excerpt from the start of an open post and closes its handle.</summary>
    /// <param name="handle">Readable handle owned by the scanner.</param>
    /// <returns>Parsed fields and the owned excerpt bytes.</returns>
    internal static (WyamFrontmatterReader.FrontmatterResult Fields, byte[] Excerpt) ReadPostContents(SafeFileHandle handle)
    {
        var reader = new PostReader(handle);
        try
        {
            Span<byte> prefix = stackalloc byte[InitialReadSize];
            var read = reader.Fill(prefix);
            var available = prefix[..read];
            return TryReadContents(available, read < prefix.Length, out var result) ? result : ReadMoreContents(ref reader, available);
        }
        finally
        {
            reader.Dispose();
        }
    }

    /// <summary>Reads one post file and returns its <see cref="BlogPost"/>; returns null when the file is not a recognizable post.</summary>
    /// <param name="absolutePath">Absolute path to the post file.</param>
    /// <param name="docsRoot">Absolute docs root.</param>
    /// <returns>The parsed post, or null when the file isn't a Wyam-style post.</returns>
    private static BlogPost? TryReadPost(in FilePath absolutePath, in DirectoryPath docsRoot)
    {
        var fileName = Path.GetFileNameWithoutExtension(absolutePath.AsSpan());
        if (fileName.Length <= DatePrefixLength
            || fileName[YearMonthSeparatorIndex] != '-'
            || fileName[MonthDaySeparatorIndex] != '-'
            || fileName[DateSlugSeparatorIndex] != '-')
        {
            return null;
        }

        var datePart = fileName[..DateLength];
        if (!DateOnly.TryParseExact(
            datePart,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var fileDate))
        {
            return null;
        }

        var slugChars = fileName[DatePrefixLength..];
        var slugBytes = new byte[Encoding.UTF8.GetByteCount(slugChars)];
        _ = Encoding.UTF8.GetBytes(slugChars, slugBytes);
        var (fm, excerpt) = ReadPostContents(File.OpenHandle(absolutePath.Value));

        var published = fm.Published == default ? fileDate : fm.Published;
        var titleBytes = fm.Title is [_, ..] ? fm.Title : HumanizeAsciiSlug(slugBytes);

        // BCL boundary: Path.GetRelativePath operates on string paths.
        FilePath relativePath = Path.GetRelativePath(docsRoot.Value, absolutePath.Value);
        relativePath = relativePath.Replace('\\', '/');
        var relativeUrlBytes = Utf8Encoder.Encode(relativePath.Value);

        return new(
            relativePath,
            relativeUrlBytes,
            slugBytes,
            titleBytes,
            fm.Lead,
            fm.Description,
            fm.Author,
            published,
            fm.Tags,
            excerpt);
    }

    /// <summary>Extends a full read window until the requested post data is complete.</summary>
    /// <param name="reader">Reader positioned immediately after the prefix.</param>
    /// <param name="prefix">Bytes already read from the start of the post.</param>
    /// <returns>Parsed fields and the owned excerpt bytes.</returns>
    private static (WyamFrontmatterReader.FrontmatterResult Fields, byte[] Excerpt) ReadMoreContents(scoped ref PostReader reader, scoped ReadOnlySpan<byte> prefix)
    {
        byte[]? rented = null;
        try
        {
            var buffered = prefix;
            Span<byte> probe = stackalloc byte[1];
            while (true)
            {
                if (reader.Fill(probe) is 0)
                {
                    _ = TryReadContents(buffered, true, out var complete);
                    return complete;
                }

                var requested = GetExpandedCapacity(buffered.Length);
                var expanded = ArrayPool<byte>.Shared.Rent(requested);
                buffered.CopyTo(expanded);
                if (rented is not null)
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }

                rented = expanded;
                rented[buffered.Length] = probe[0];
                var used = buffered.Length + 1;
                var remainder = rented.AsSpan(used);
                var read = reader.Fill(remainder);
                buffered = rented.AsSpan(0, used + read);
                if (TryReadContents(buffered, read < remainder.Length, out var result))
                {
                    return result;
                }
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Returns the room required for at least one more element in a full buffer.</summary>
    /// <param name="capacity">Current buffer capacity.</param>
    /// <returns>The next capacity to request from the pool.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetExpandedCapacity(int capacity) =>
        Math.Max(capacity + 1, (int)Math.Min(capacity * BufferGrowthFactor, Array.MaxLength));

    /// <summary>Parses the post data once both the header and excerpt boundaries are known.</summary>
    /// <param name="bytes">Post bytes available so far.</param>
    /// <param name="endOfInput">Whether there are no further bytes.</param>
    /// <param name="result">Parsed fields and the excerpt when complete.</param>
    /// <returns>Whether no further reads are needed.</returns>
    private static bool TryReadContents(
        ReadOnlySpan<byte> bytes,
        bool endOfInput,
        out (WyamFrontmatterReader.FrontmatterResult Fields, byte[] Excerpt) result)
    {
        var markdown = Utf8Bom.Strip(bytes);
        if (!WyamFrontmatterReader.TryLocateHeader(markdown, endOfInput, out var header, out var bodyStart)
            || !TryFindExcerpt(markdown[bodyStart..], endOfInput, out var excerpt))
        {
            result = default;
            return false;
        }

        result = (WyamFrontmatterReader.ParseHeader(markdown[header], bodyStart), excerpt.ToArray());
        return true;
    }

    /// <summary>Identifies the first accepted body line only when its entire content is available.</summary>
    /// <param name="body">Available body bytes.</param>
    /// <param name="endOfInput">Whether an unterminated line is actually complete.</param>
    /// <param name="excerpt">Trimmed excerpt bytes when found.</param>
    /// <returns>Whether the excerpt is found or the body is exhausted.</returns>
    private static bool TryFindExcerpt(ReadOnlySpan<byte> body, bool endOfInput, out ReadOnlySpan<byte> excerpt)
    {
        while (!body.IsEmpty)
        {
            var lineEnd = body.IndexOf((byte)'\n');
            if (lineEnd < 0)
            {
                if (!endOfInput)
                {
                    break;
                }

                lineEnd = body.Length;
            }

            var line = body[..lineEnd].TrimEnd((byte)'\r').Trim((byte)' ').Trim((byte)'\t');
            if (!line.IsEmpty && !line.StartsWith("#"u8) && !line.SequenceEqual("---"u8))
            {
                excerpt = line;
                return true;
            }

            if (lineEnd >= body.Length)
            {
                break;
            }

            body = body[(lineEnd + 1)..];
        }

        excerpt = [];
        return endOfInput;
    }

    /// <summary>Title-cases <c>my-cool-post</c> ASCII slug bytes into <c>My Cool Post</c> as a fallback when no Title frontmatter is present.</summary>
    /// <param name="slug">UTF-8 slug bytes.</param>
    /// <returns>Spaced title-case rendering as UTF-8 bytes.</returns>
    private static byte[] HumanizeAsciiSlug(ReadOnlySpan<byte> slug)
    {
        var outputLength = GetHumanizedLength(slug);
        if (outputLength is 0)
        {
            return [];
        }

        var dst = new byte[outputLength];
        var write = 0;
        var titleCaseNext = true;
        var pendingSpace = false;
        for (var i = 0; i < slug.Length; i++)
        {
            var c = slug[i];
            if (c is (byte)'-')
            {
                pendingSpace = write is not 0;
                titleCaseNext = true;
                continue;
            }

            if (pendingSpace)
            {
                var separatorIndex = write++;
                dst[separatorIndex] = (byte)' ';
                pendingSpace = false;
            }

            var titleIndex = write++;
            dst[titleIndex] = titleCaseNext ? AsciiToUpperByte(c) : c;
            titleCaseNext = false;
        }

        return dst;
    }

    /// <summary>Counts the bytes needed for the humanized title.</summary>
    /// <param name="slug">ASCII slug bytes.</param>
    /// <returns>Output length.</returns>
    private static int GetHumanizedLength(ReadOnlySpan<byte> slug)
    {
        var outputLength = 0;
        var pendingSpace = false;
        for (var i = 0; i < slug.Length; i++)
        {
            if (slug[i] is (byte)'-')
            {
                pendingSpace = outputLength is not 0;
                continue;
            }

            if (pendingSpace)
            {
                outputLength++;
                pendingSpace = false;
            }

            outputLength++;
        }

        return outputLength;
    }

    /// <summary>Folds an ASCII letter to uppercase; non-letters pass through unchanged.</summary>
    /// <param name="b">UTF-8 byte.</param>
    /// <returns>Uppercased byte.</returns>
    private static byte AsciiToUpperByte(byte b) =>
        b is >= (byte)'a' and <= (byte)'z' ? (byte)(b - AsciiByteHelpers.AsciiCaseBit) : b;

    /// <summary>Reads an owned post handle sequentially.</summary>
    /// <param name="handle">Readable handle owned by this reader.</param>
    private ref struct PostReader(SafeFileHandle handle)
    {
#if !NET11_0_OR_GREATER
        /// <summary>FileStream's unbuffered setting. The reader supplies its own buffer.</summary>
        private const int Unbuffered = 1;

        /// <summary>Stream used when the runtime does not support offset reads for this handle.</summary>
        private FileStream? _fallback;
#endif

        /// <summary>Next offset in the post.</summary>
        private long _offset;

        /// <summary>Fills the destination, stopping early only at end of input.</summary>
        /// <param name="destination">Storage for the next bytes.</param>
        /// <returns>Number of bytes read.</returns>
        public int Fill(scoped Span<byte> destination)
        {
            var used = 0;
            while (used < destination.Length)
            {
                var read = Read(destination[used..]);
                if (read is 0)
                {
                    break;
                }

                used += read;
            }

            return used;
        }

        /// <summary>Closes the source handle.</summary>
        public void Dispose()
        {
#if !NET11_0_OR_GREATER
            if (_fallback is not null)
            {
                _fallback.Dispose();
                return;
            }
#endif
            handle.Dispose();
        }

        /// <summary>Reads the next available bytes.</summary>
        /// <param name="destination">Storage for the next bytes.</param>
        /// <returns>Number of bytes read, or zero at end of input.</returns>
        private int Read(scoped Span<byte> destination)
        {
#if !NET11_0_OR_GREATER
            if (_fallback is not null)
            {
                return _fallback.Read(destination);
            }

            try
            {
                return ReadAtOffset(destination);
            }
            catch (NotSupportedException)
            {
                // .NET 10 rejects nonseekable handles before reading any bytes.
                _fallback = new(handle, FileAccess.Read, Unbuffered);
                return _fallback.Read(destination);
            }
#else
            return ReadAtOffset(destination);
#endif
        }

        /// <summary>Reads available bytes and advances the next requested offset.</summary>
        /// <param name="destination">Storage for the next bytes.</param>
        /// <returns>Number of bytes read.</returns>
        private int ReadAtOffset(scoped Span<byte> destination)
        {
            var read = RandomAccess.Read(handle, destination, _offset);
            _offset += read;
            return read;
        }
    }
}
