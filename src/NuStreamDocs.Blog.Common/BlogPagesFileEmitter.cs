// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Blog.Common;

/// <summary>Emits a literate-nav <c>.pages</c> override that pins blog posts in publish-date-descending order.</summary>
public static class BlogPagesFileEmitter
{
    /// <summary>Initial byte capacity for the rendered <c>.pages</c> file.</summary>
    private const int InitialCapacity = 1024;

    /// <summary>Gets the YAML list-item prefix (two spaces, dash, space).</summary>
    private static ReadOnlySpan<byte> ListItemPrefix => "  - "u8;

    /// <summary>Renders the <c>.pages</c> override bytes for the supplied <paramref name="posts"/>.</summary>
    /// <param name="posts">Posts already ordered newest-first by the scanner.</param>
    /// <returns>UTF-8 bytes of the rendered <c>.pages</c> file.</returns>
    public static byte[] Render(BlogPost[] posts)
    {
        using var rental = PageBuilderPool.Rent(InitialCapacity);
        Write(rental.Writer, posts);
        return rental.Writer.WrittenSpan.ToArray();
    }

    /// <summary>Writes the <c>.pages</c> override into <paramref name="writer"/>.</summary>
    /// <param name="writer">Target byte buffer.</param>
    /// <param name="posts">Posts already ordered newest-first by the scanner.</param>
    public static void Write(IBufferWriter<byte> writer, BlogPost[] posts)
    {
        writer.Write("nav:\n  - index.md\n"u8);

        for (var i = 0; i < posts.Length; i++)
        {
            var path = posts[i].RelativePath.AsSpan();
            var fileName = path[(path.LastIndexOfAny('/', '\\') + 1)..];
            if (fileName.IsEmpty)
            {
                continue;
            }

            writer.Write(ListItemPrefix);
            var target = writer.GetSpan(Encoding.UTF8.GetByteCount(fileName));
            writer.Advance(Encoding.UTF8.GetBytes(fileName, target));
            writer.Write("\n"u8);
        }
    }
}
