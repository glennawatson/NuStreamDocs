// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Components;

/// <summary>One <c>/// name | argument</c> block: its name, argument, indented option lines and Markdown body.</summary>
/// <param name="name">Component name, such as <c>card</c>.</param>
/// <param name="argument">Text after the <c>|</c> on the opener line; empty when absent.</param>
/// <param name="options">Indented <c>key: value</c> lines straight after the opener.</param>
/// <param name="body">Markdown between the options and the closing fence.</param>
/// <param name="end">Offset just past the closing fence line.</param>
internal readonly ref struct ComponentBlock(
    ReadOnlySpan<byte> name,
    ReadOnlySpan<byte> argument,
    ReadOnlySpan<byte> options,
    ReadOnlySpan<byte> body,
    int end)
{
    /// <summary>Gets the component name.</summary>
    public ReadOnlySpan<byte> Name { get; } = name;

    /// <summary>Gets the opener argument.</summary>
    public ReadOnlySpan<byte> Argument { get; } = argument;

    /// <summary>Gets the option lines.</summary>
    public ReadOnlySpan<byte> Options { get; } = options;

    /// <summary>Gets the Markdown body.</summary>
    public ReadOnlySpan<byte> Body { get; } = body;

    /// <summary>Gets the offset just past the closing fence line.</summary>
    public int End { get; } = end;
}
