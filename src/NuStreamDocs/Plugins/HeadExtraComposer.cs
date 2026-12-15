// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins.ExtraAssets;

namespace NuStreamDocs.Plugins;

/// <summary>
/// Walks a plugin list and concatenates every <see cref="IHeadExtraProvider"/>'s contribution into
/// a single UTF-8 byte array. Duplicate <c>&lt;link rel="preconnect"&gt;</c> lines from
/// independent providers are folded to a single emission, and caller-registered extra assets emit
/// last so custom stylesheets and scripts override built-in plugin defaults.
/// </summary>
public static class HeadExtraComposer
{
    /// <summary>Gets the prefix identifying preconnect hints.</summary>
    private static ReadOnlySpan<byte> PreconnectPrefix => "<link rel=\"preconnect\""u8;

    /// <summary>Composes the head-extras byte array from every provider in <paramref name="plugins"/>.</summary>
    /// <param name="plugins">Registered plugins.</param>
    /// <returns>UTF-8 bytes; empty when no provider was registered.</returns>
    public static byte[] Compose(IPlugin[] plugins)
    {
        ArrayBufferWriter<byte>? output = null;
        ArrayBufferWriter<byte>? scratch = null;
        HashSet<byte[]>? seenPreconnects = null;

        AppendProviders(plugins, emitExtraAssets: false, ref output, ref scratch, ref seenPreconnects);
        AppendProviders(plugins, emitExtraAssets: true, ref output, ref scratch, ref seenPreconnects);

        return output is null ? [] : [.. output.WrittenSpan];
    }

    /// <summary>Appends providers matching <paramref name="emitExtraAssets"/> into <paramref name="output"/>.</summary>
    /// <param name="plugins">Registered plugins.</param>
    /// <param name="emitExtraAssets">Whether to emit <see cref="ExtraAssetsPlugin"/> instances or non-extra-asset providers.</param>
    /// <param name="output">Lazily-initialized destination writer.</param>
    /// <param name="scratch">Lazily-initialized per-provider scratch buffer.</param>
    /// <param name="seenPreconnects">Lazily-initialized set of preconnect-line byte arrays already emitted.</param>
    private static void AppendProviders(
        IPlugin[] plugins,
        bool emitExtraAssets,
        ref ArrayBufferWriter<byte>? output,
        ref ArrayBufferWriter<byte>? scratch,
        ref HashSet<byte[]>? seenPreconnects)
    {
        for (var i = 0; i < plugins.Length; i++)
        {
            if (plugins[i] is not IHeadExtraProvider provider || (provider is ExtraAssetsPlugin) != emitExtraAssets)
            {
                continue;
            }

            scratch ??= new();
            scratch.ResetWrittenCount();
            provider.WriteHeadExtra(scratch);

            if (scratch.WrittenCount is 0)
            {
                continue;
            }

            output ??= new();
            AppendDeduped(output, scratch.WrittenSpan, ref seenPreconnects);
        }
    }

    /// <summary>Appends <paramref name="source"/> to <paramref name="output"/>, skipping preconnect lines already present in <paramref name="seenPreconnects"/>.</summary>
    /// <param name="output">Destination writer.</param>
    /// <param name="source">One provider's UTF-8 output.</param>
    /// <param name="seenPreconnects">Lazily-initialized set of preconnect-line byte arrays already emitted.</param>
    private static void AppendDeduped(
        ArrayBufferWriter<byte> output,
        ReadOnlySpan<byte> source,
        ref HashSet<byte[]>? seenPreconnects)
    {
        var cursor = source;
        while (cursor is [_, ..])
        {
            var newline = cursor.IndexOf((byte)'\n');
            var lineLength = newline >= 0 ? newline + 1 : cursor.Length;
            var line = cursor[..lineLength];

            if (line.StartsWith(PreconnectPrefix))
            {
                seenPreconnects ??= [with(ByteArrayComparer.Instance)];
                var key = newline >= 0 ? line[..newline] : line;
                if (key[^1] is (byte)'\r')
                {
                    key = key[..^1];
                }

                if (!seenPreconnects.AsUtf8Lookup().Add(key))
                {
                    cursor = cursor[lineLength..];
                    continue;
                }
            }

            HeadExtraWriter.WriteUtf8(output, line);
            cursor = cursor[lineLength..];
        }
    }
}
