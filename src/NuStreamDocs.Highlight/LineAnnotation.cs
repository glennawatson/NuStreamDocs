// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Highlight;

/// <summary>A directive or callout extracted from a single source line.</summary>
[System.Diagnostics.DebuggerDisplay("LineAnnotation: Kind={Kind}, Callout={CalloutNumber}")]
internal readonly record struct LineAnnotation
{
    /// <summary>Nonnegative directive kind or negated callout number.</summary>
    private readonly sbyte _code;

    /// <summary>Initializes a new instance of the <see cref="LineAnnotation"/> struct.</summary>
    /// <param name="kind">Diff or focus line classification.</param>
    /// <param name="calloutNumber">Callout number from 1 through 99, or zero when none.</param>
    internal LineAnnotation(LineAnnotationKind kind, int calloutNumber) =>
        _code = calloutNumber > 0 ? (sbyte)-calloutNumber : (sbyte)kind;

    /// <summary>Gets the diff or focus classification.</summary>
    internal LineAnnotationKind Kind => _code < 0 ? LineAnnotationKind.None : (LineAnnotationKind)_code;

    /// <summary>Gets the positive badge number, or zero when no badge is present.</summary>
    internal int CalloutNumber => _code < 0 ? -_code : 0;
}
