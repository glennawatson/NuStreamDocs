// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Highlight.Languages.Common.Families;

/// <summary>Common keywords for ML-family lexers.</summary>
internal static class MlFamilyShared
{
    /// <summary>Gets the common control-flow / pattern-match keywords every ML-family dialect ships with, as a space-separated literal.</summary>
    public static ReadOnlySpan<byte> CommonKeywordsLiteral => "if then else case of let in as where"u8;
}
