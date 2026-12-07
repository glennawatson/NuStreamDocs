// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Common;

/// <summary>Composes strings from text fragments and invariant integers without intermediate strings.</summary>
/// <remarks>
/// A nonempty result is a new string, even when all but one input are empty.
/// </remarks>
public static class StringCompose
{
    /// <summary>Char count of <c>int.MinValue</c> rendered via <c>int.TryFormat</c> (sign + 10 digits).</summary>
    private const int Int32MinValueCharCount = 11;

    /// <summary>Decimal-base divisor used when measuring digit counts.</summary>
    private const int DecimalBase = 10;

    /// <summary>Allocates one string equal to <paramref name="a"/> + <paramref name="b"/>.</summary>
    /// <param name="a">First fragment.</param>
    /// <param name="b">Second fragment.</param>
    /// <returns>Composed string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string Concat(string a, string b) =>
        string.Concat(Fragment(a).AsSpan(), Fragment(b));

    /// <summary>Allocates one string equal to <paramref name="a"/> + <paramref name="b"/> + <paramref name="c"/>.</summary>
    /// <param name="a">First fragment.</param>
    /// <param name="b">Second fragment.</param>
    /// <param name="c">Third fragment.</param>
    /// <returns>Composed string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string Concat(string a, string b, string c) =>
        string.Concat(Fragment(a).AsSpan(), Fragment(b), Fragment(c));

    /// <summary>Allocates one string equal to <paramref name="a"/> + <paramref name="b"/> + <paramref name="c"/> + <paramref name="d"/>.</summary>
    /// <param name="a">First fragment.</param>
    /// <param name="b">Second fragment.</param>
    /// <param name="c">Third fragment.</param>
    /// <param name="d">Fourth fragment.</param>
    /// <returns>Composed string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string Concat(string a, string b, string c, string d) =>
        string.Concat(Fragment(a).AsSpan(), Fragment(b), Fragment(c), Fragment(d));

    /// <summary>Allocates one string equal to <paramref name="a"/> + <paramref name="b"/> + <paramref name="c"/> + <paramref name="d"/> + <paramref name="e"/>.</summary>
    /// <param name="a">First fragment.</param>
    /// <param name="b">Second fragment.</param>
    /// <param name="c">Third fragment.</param>
    /// <param name="d">Fourth fragment.</param>
    /// <param name="e">Fifth fragment.</param>
    /// <returns>Composed string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string Concat(string a, string b, string c, string d, string e)
    {
        ReadOnlySpan<string> fragments = [Fragment(a), Fragment(b), Fragment(c), Fragment(d), Fragment(e)];
        return string.Concat(fragments);
    }

    /// <summary>Allocates one string equal to <paramref name="prefix"/> + decimal-formatted <paramref name="value"/>.</summary>
    /// <param name="prefix">Constant prefix.</param>
    /// <param name="value">Integer value to render.</param>
    /// <returns>Composed string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string ConcatInt(string prefix, int value) =>
        string.Create(prefix.Length + DecimalDigitCount(value), (prefix, value), static (span, p) =>
        {
            p.prefix.AsSpan().CopyTo(span);
            _ = p.value.TryFormat(span[p.prefix.Length..], out _, default, CultureInfo.InvariantCulture);
        });

    /// <summary>Allocates one string equal to <paramref name="prefix"/> + decimal-formatted <paramref name="value"/> + <paramref name="suffix"/>.</summary>
    /// <param name="prefix">Constant prefix.</param>
    /// <param name="value">Integer value to render.</param>
    /// <param name="suffix">Constant suffix.</param>
    /// <returns>Composed string.</returns>
    public static string ConcatInt(string prefix, int value, string suffix)
    {
        var digitCount = DecimalDigitCount(value);
        return string.Create(prefix.Length + digitCount + suffix.Length, (prefix, value, suffix), static (span, p) =>
        {
            p.prefix.AsSpan().CopyTo(span);
            var i = p.prefix.Length;
            _ = p.value.TryFormat(span[i..], out var written, default, CultureInfo.InvariantCulture);
            i += written;
            p.suffix.AsSpan().CopyTo(span[i..]);
        });
    }

    /// <summary>Counts the decimal digits (including a leading sign for negatives) needed to render <paramref name="value"/>.</summary>
    /// <param name="value">Integer to inspect.</param>
    /// <returns>Number of chars <c>int.TryFormat</c> will write.</returns>
    public static int DecimalDigitCount(int value)
    {
        if (value == int.MinValue)
        {
            return Int32MinValueCharCount;
        }

        var sign = value < 0 ? 1 : 0;
        var n = value < 0 ? -value : value;
        if (n is 0)
        {
            return 1;
        }

        var d = 0;
        while (n > 0)
        {
            d++;
            n /= DecimalBase;
        }

        return sign + d;
    }

    /// <summary>Exposes a complete fragment without treating a null reference as empty text.</summary>
    /// <param name="value">Required input fragment.</param>
    /// <returns>The input characters.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Fragment(string value) => value.Length is 0 ? string.Empty : value;
}
