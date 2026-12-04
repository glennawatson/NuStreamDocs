// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Theme.Common;

/// <summary>Formats the URL and repository label values rendered by the shared page shell.</summary>
internal static class ThemeUrlFormatter
{
    /// <summary>Appends a UTF-8 page path using forward slashes.</summary>
    /// <param name="prefix">Configured base URL including its trailing slash.</param>
    /// <param name="path">Page path without a leading slash.</param>
    /// <returns>The complete URL bytes.</returns>
    internal static byte[] AppendPath(ReadOnlySpan<byte> prefix, ReadOnlySpan<char> path)
    {
        var output = new byte[prefix.Length + Encoding.UTF8.GetByteCount(path)];
        prefix.CopyTo(output);
        var destination = output.AsSpan(prefix.Length);
        _ = Encoding.UTF8.GetBytes(path, destination);
        destination.Replace((byte)'\\', (byte)'/');
        return output;
    }

    /// <summary>Returns the last two repository path segments for the source link label.</summary>
    /// <param name="repoUrl">Configured UTF-8 repository URL.</param>
    /// <returns>The label, or the original URL when the segments cannot be determined.</returns>
    internal static byte[] BuildRepoLabel(byte[] repoUrl)
    {
        var original = repoUrl.AsSpan();
        if (original.IsEmpty)
        {
            return [];
        }

        var span = original.TrimEnd((byte)'/');
        var lastSlash = span.LastIndexOf((byte)'/');
        if (lastSlash < 0)
        {
            return [.. original];
        }

        var head = span[..lastSlash];
        var tail = span[(lastSlash + 1)..];
        var prevSlash = head.LastIndexOf((byte)'/');
        var owner = prevSlash < 0 ? head : head[(prevSlash + 1)..];
        return owner.IsEmpty ? [.. original] : Utf8Concat.Concat(owner, "/"u8, tail);
    }
}
