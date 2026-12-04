// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Playgrounds;

/// <summary>Parsed request data valid while the decoded fence body is available.</summary>
/// <param name="method">Uppercase HTTP method bytes.</param>
/// <param name="url">Target endpoint URL bytes.</param>
/// <param name="headerLines">Unsplit UTF-8 header lines, excluding the body separator.</param>
/// <param name="body">Optional UTF-8 request body bytes.</param>
[System.Diagnostics.DebuggerDisplay("HttpRequestSpec: {Method.Length} bytes")]
internal readonly ref struct HttpRequestSpec(
    ReadOnlySpan<byte> method,
    ReadOnlySpan<byte> url,
    ReadOnlySpan<byte> headerLines,
    ReadOnlySpan<byte> body)
{
    /// <summary>Gets the uppercase HTTP method.</summary>
    internal ReadOnlySpan<byte> Method { get; } = method;

    /// <summary>Gets the target URL.</summary>
    internal ReadOnlySpan<byte> Url { get; } = url;

    /// <summary>Gets the unsplit header lines.</summary>
    internal ReadOnlySpan<byte> HeaderLines { get; } = headerLines;

    /// <summary>Gets the optional request body.</summary>
    internal ReadOnlySpan<byte> Body { get; } = body;
}
