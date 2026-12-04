// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Caching;

/// <summary>Computes the manifest fingerprint for the current build pipeline so the incremental cache invalidates whenever generator or plugin binaries change.</summary>
internal static class BuildFingerprint
{
    /// <summary>Initial capacity for the core build fingerprint.</summary>
    private const int CoreFingerprintCapacity = 256;

    /// <summary>Estimated bytes contributed by each plugin identity.</summary>
    private const int PluginFingerprintCapacity = 96;

    /// <summary>Length of a GUID in its canonical dashed form.</summary>
    private const int ModuleIdLength = 36;

    /// <summary>Assembly identity bytes for loaded plugin assemblies.</summary>
    private static readonly ConditionalWeakTable<Assembly, byte[]> AssemblyIdentities = new();

    /// <summary>Returns the cache fingerprint for the current build configuration.</summary>
    /// <param name="plugins">Registered plugins, in execution order.</param>
    /// <param name="options">Pipeline options that affect emitted output.</param>
    /// <returns>Raw SHA-256 digest bytes for this build shape.</returns>
    internal static byte[] Create(IPlugin[] plugins, in BuildPipelineOptions options)
    {
        using var rental = PageBuilderPool.Rent(CoreFingerprintCapacity + (plugins.Length * PluginFingerprintCapacity));
        var buffer = rental.Writer;
        buffer.Write("core="u8);
        AppendTypeFingerprint(buffer, typeof(BuildPipeline));
        buffer.Write(options.UseDirectoryUrls ? "|dir=1"u8 : "|dir=0"u8);
        buffer.Write(options.IncludeDrafts ? "|drafts=1"u8 : "|drafts=0"u8);

        for (var i = 0; i < plugins.Length; i++)
        {
            buffer.Write("|plugin="u8);
            Utf8StringWriter.Write(buffer, plugins[i].Name);
            buffer.Write("|"u8);
            AppendTypeFingerprint(buffer, plugins[i].GetType());
        }

        return SHA256.HashData(buffer.WrittenSpan);
    }

    /// <summary>Appends the fingerprint components for <paramref name="type"/>.</summary>
    /// <param name="buffer">Fingerprint sink.</param>
    /// <param name="type">Type whose assembly identity is appended.</param>
    internal static void AppendTypeFingerprint(ArrayBufferWriter<byte> buffer, Type type)
    {
        buffer.Write(AssemblyIdentities.GetValue(type.Assembly, EncodeAssemblyIdentity));
        var fullName = type.FullName;
        if (fullName is not null)
        {
            Utf8StringWriter.Write(buffer, fullName);
        }
    }

    /// <summary>Encodes the assembly name and module identifier for a fingerprint.</summary>
    /// <param name="assembly">Assembly to identify.</param>
    /// <returns>Assembly identity bytes ending just before the type name.</returns>
    private static byte[] EncodeAssemblyIdentity(Assembly assembly)
    {
        var name = assembly.GetName().Name.AsSpan();
        var nameLength = Encoding.UTF8.GetByteCount(name);
        var identity = new byte[nameLength + 1 + ModuleIdLength + 1];
        _ = Encoding.UTF8.GetBytes(name, identity);
        identity[nameLength] = (byte)'|';
        _ = assembly.ManifestModule.ModuleVersionId.TryFormat(identity.AsSpan(nameLength + 1, ModuleIdLength), out _);
        identity[^1] = (byte)'|';
        return identity;
    }
}
