// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.ReadingTime;

/// <summary>Configuration for <see cref="ReadingTimePlugin"/>.</summary>
/// <param name="WordsPerMinute">Reading speed used to turn a word count into minutes; values below 1 fall back to the default.</param>
/// <param name="Label">UTF-8 text shown after the minute count, for example <c>min read</c>.</param>
[System.Diagnostics.DebuggerDisplay("ReadingTimeOptions: {WordsPerMinute} wpm")]
public sealed record ReadingTimeOptions(int WordsPerMinute, byte[] Label)
{
    /// <summary>Typical adult silent reading speed.</summary>
    private const int AverageAdultWordsPerMinute = 200;

    /// <summary>Gets the default reading speed in words per minute.</summary>
    public static int DefaultWordsPerMinute => AverageAdultWordsPerMinute;

    /// <summary>Gets the default label text.</summary>
    public static byte[] DefaultLabel { get; } = [.. "min read"u8];

    /// <summary>Gets the default options: 200 words per minute and the <c>min read</c> label.</summary>
    public static ReadingTimeOptions Default => new(DefaultWordsPerMinute, DefaultLabel);
}
