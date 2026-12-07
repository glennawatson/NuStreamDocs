// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Links;

/// <summary>Maps source-relative paths to served-page URL bytes.</summary>
public static class ServedUrlBytes
{
    /// <summary>Returns served URL bytes for <paramref name="path"/>.</summary>
    /// <param name="path">Source-relative path.</param>
    /// <param name="useDirectoryUrls">True for directory URLs.</param>
    /// <returns>UTF-8 URL bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] FromPath(in FilePath path, bool useDirectoryUrls) =>
        Utf8MarkdownUrl.FromServedPath(path, useDirectoryUrls, false);

    /// <summary>Returns served URL bytes for <paramref name="path"/>.</summary>
    /// <param name="path">Source-relative path.</param>
    /// <param name="useDirectoryUrls">True for directory URLs.</param>
    /// <param name="leadingSlash">True to prefix the result with <c>/</c>.</param>
    /// <returns>UTF-8 URL bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] FromPath(in FilePath path, bool useDirectoryUrls, bool leadingSlash) =>
        Utf8MarkdownUrl.FromServedPath(path, useDirectoryUrls, leadingSlash);
}
