// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Highlight.Languages.Common.Families;

/// <summary>Common keywords for Lisp-family lexers.</summary>
internal static class LispFamilyShared
{
    /// <summary>Gets the common control-flow / binding forms shared across Lisp dialects, as a space-separated literal.</summary>
    public static ReadOnlySpan<byte> CommonKeywordsLiteral =>
        "if when unless cond case and or not do let lambda quote"u8;
}
