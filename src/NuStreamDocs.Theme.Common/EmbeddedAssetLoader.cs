// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Reflection;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Theme.Common;

/// <summary>Reads theme assets out of an assembly's embedded-resource table.</summary>
public static class EmbeddedAssetLoader
{
    /// <summary>Maximum name length handled without renting a temporary buffer.</summary>
    private const int StackNameCapacity = 512;

    /// <summary>Gets the embedded-resource subfolder segment between the root namespace and the file path.</summary>
    private static ReadOnlySpan<byte> TemplatesSegment => "Templates."u8;

    /// <summary>Reads <paramref name="relativePath"/> as a UTF-8 byte array.</summary>
    /// <param name="owningAssembly">Assembly that embeds the resource.</param>
    /// <param name="resourcePrefix">Root namespace prefix MSBuild prepends to the resource.</param>
    /// <param name="relativePath">Forward-slashed path under the <c>Templates/</c> root.</param>
    /// <returns>The asset bytes.</returns>
    /// <exception cref="FileNotFoundException">The assembly does not contain the requested asset.</exception>
    public static byte[] ReadBytes(Assembly owningAssembly, in ApiCompatString resourcePrefix, in FilePath relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(resourcePrefix.Value);
        ArgumentException.ThrowIfNullOrEmpty(relativePath.Value);

        var name = ManifestResourceName(resourcePrefix, relativePath);
        using var stream = owningAssembly.GetManifestResourceStream(name)
                           ?? throw new FileNotFoundException(
                               $"Embedded asset '{relativePath.Value}' not found.",
                               relativePath.Value);

        var buffer = new byte[checked((int)stream.Length)];
        for (var read = 0; read < buffer.Length;)
        {
            var step = stream.Read(buffer, read, buffer.Length - read);
            if (step is 0)
            {
                break;
            }

            read += step;
        }

        return buffer;
    }

    /// <summary>Translates a folder-path asset key to the MSBuild manifest resource name as UTF-8 bytes.</summary>
    /// <param name="resourcePrefix">Root namespace prefix MSBuild prepends to the resource.</param>
    /// <param name="relativePath">Forward-slashed path under <c>Templates/</c>.</param>
    /// <returns>The fully-qualified manifest resource name as UTF-8 bytes.</returns>
    public static byte[] ToResourceName(in ApiCompatString resourcePrefix, in FilePath relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(resourcePrefix.Value ?? string.Empty, "prefix");
        ArgumentException.ThrowIfNullOrEmpty(relativePath.Value ?? string.Empty, "rel");

        var buffer = new byte[ResourceNameSize(resourcePrefix, relativePath)];
        WriteResourceName(buffer, resourcePrefix, relativePath);
        return buffer;
    }

    /// <summary>Returns the resource name required by the assembly lookup API.</summary>
    /// <param name="prefix">Root namespace prefix.</param>
    /// <param name="path">Asset path under the templates directory.</param>
    /// <returns>The manifest lookup name.</returns>
    private static ApiCompatString ManifestResourceName(in ApiCompatString prefix, in FilePath path)
    {
        var length = ResourceNameSize(prefix, path);
        byte[]? rental = null;
        Span<byte> buffer = length <= StackNameCapacity
            ? stackalloc byte[length]
            : (rental = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
        try
        {
            WriteResourceName(buffer, prefix, path);
            return Encoding.UTF8.GetString(buffer);
        }
        finally
        {
            if (rental is not null)
            {
                ArrayPool<byte>.Shared.Return(rental);
            }
        }
    }

    /// <summary>Returns the UTF-8 length of the translated resource name.</summary>
    /// <param name="prefix">Root namespace prefix.</param>
    /// <param name="path">Asset path under the templates directory.</param>
    /// <returns>The number of bytes needed for the resource name.</returns>
    private static int ResourceNameSize(in ApiCompatString prefix, in FilePath path) =>
        checked(Encoding.UTF8.GetByteCount(prefix.Value.AsSpan()) + TemplatesSegment.Length + Encoding.UTF8.GetByteCount(path.AsSpan()));

    /// <summary>Writes the qualified resource name, applying MSBuild's directory substitutions.</summary>
    /// <param name="buffer">Destination of the exact UTF-8 name length.</param>
    /// <param name="prefix">Root namespace prefix.</param>
    /// <param name="path">Asset path under the templates directory.</param>
    private static void WriteResourceName(Span<byte> buffer, in ApiCompatString prefix, in FilePath path)
    {
        var prefixLength = Encoding.UTF8.GetBytes(prefix.Value.AsSpan(), buffer);
        TemplatesSegment.CopyTo(buffer[prefixLength..]);
        var relative = buffer[(prefixLength + TemplatesSegment.Length)..];
        _ = Encoding.UTF8.GetBytes(path.AsSpan(), relative);

        var lastSlash = relative.LastIndexOf((byte)'/');
        for (var i = 0; i < relative.Length; i++)
        {
            relative[i] = relative[i] switch
            {
                (byte)'/' => (byte)'.',
                (byte)'@' or (byte)'-' when i < lastSlash => (byte)'_',
                _ => relative[i]
            };
        }
    }
}
