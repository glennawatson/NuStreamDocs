// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Caching;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Checks the bytes that identify a build's cache compatibility.</summary>
public class BuildFingerprintTests
{
    /// <summary>Fingerprint bytes preserve both options, type identity, plugin registration order, and raw plugin names.</summary>
    /// <param name="directoryUrls">Whether pages use directory URLs.</param>
    /// <param name="includeDrafts">Whether the build includes drafts.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task Create_KnownOptionsAndTypes_MatchesAssemblyLocalFormat(bool directoryUrls, bool includeDrafts)
    {
        IPlugin[] plugins = [new ByteNamedPlugin([.. "local|é"u8]), new SecondaryPlugin(), new ByteNamedPlugin([]), new ByteNamedPlugin([byte.MaxValue])];
        var options = BuildPipelineOptions.Default with { UseDirectoryUrls = directoryUrls, IncludeDrafts = includeDrafts };
        var first = BuildFingerprint.Create(plugins, options);
        var firstExpected = CalculateExpectedDigest(plugins, directoryUrls, includeDrafts);

        Array.Reverse(plugins);
        var reversed = BuildFingerprint.Create(plugins, options);
        var reversedExpected = CalculateExpectedDigest(plugins, directoryUrls, includeDrafts);

        await Assert.That(CryptographicOperations.FixedTimeEquals(first, firstExpected)).IsTrue();
        await Assert.That(CryptographicOperations.FixedTimeEquals(reversed, reversedExpected)).IsTrue();
        await Assert.That(CryptographicOperations.FixedTimeEquals(first, reversed)).IsFalse();
    }

    /// <summary>Independent empty and oversized fingerprints do not retain bytes from the previous pooled write.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Create_LargeThenEmptyRegistration_DoesNotRetainPriorInput()
    {
        const int NameLength = 8 * 1024;
        var name = new byte[NameLength];
        name.AsSpan().Fill((byte)'x');
        IPlugin[] plugins = [new ByteNamedPlugin(name), new SecondaryPlugin()];
        var options = BuildPipelineOptions.Default;
        var large = BuildFingerprint.Create(plugins, options);
        var empty = BuildFingerprint.Create([], options);

        await Assert.That(CryptographicOperations.FixedTimeEquals(large, CalculateExpectedDigest(plugins, false, false))).IsTrue();
        await Assert.That(CryptographicOperations.FixedTimeEquals(empty, CalculateExpectedDigest([], false, false))).IsTrue();
    }

    /// <summary>A type without a fully qualified name still contributes its assembly identity.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AppendTypeFingerprint_GenericParameter_RetainsAssemblyAndDelimiters()
    {
        var parameter = typeof(List<>).GetGenericArguments()[0];
        ArrayBufferWriter<byte> writer = new();

        BuildFingerprint.AppendTypeFingerprint(writer, parameter);

        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(TypeIdentity(parameter));
    }

    /// <summary>Computes the expected digest using the assemblies that are actually under test.</summary>
    /// <param name="plugins">Plugins in registration order.</param>
    /// <param name="directoryUrls">Whether pages use directory URLs.</param>
    /// <param name="includeDrafts">Whether the build includes drafts.</param>
    /// <returns>The expected SHA-256 digest.</returns>
    private static byte[] CalculateExpectedDigest(IPlugin[] plugins, bool directoryUrls, bool includeDrafts)
    {
        ArrayBufferWriter<byte> input = new();
        input.Write(Encoding.UTF8.GetBytes($"core={TypeIdentity(typeof(BuildPipeline))}|dir={(directoryUrls ? 1 : 0)}|drafts={(includeDrafts ? 1 : 0)}"));
        foreach (var plugin in plugins)
        {
            input.Write("|plugin="u8);
            input.Write(plugin.Name);
            input.Write(Encoding.UTF8.GetBytes($"|{TypeIdentity(plugin.GetType())}"));
        }

        return SHA256.HashData(input.WrittenSpan);
    }

    /// <summary>Returns the current identity of <paramref name="type"/> using the cache's delimited format.</summary>
    /// <param name="type">The type being identified.</param>
    /// <returns>The identity as text.</returns>
    private static string TypeIdentity(Type type) =>
        $"{type.Assembly.GetName().Name}|{type.Assembly.ManifestModule.ModuleVersionId:D}|{type.FullName}";

    /// <summary>Supplies an unmodified byte sequence for the name.</summary>
    /// <param name="name">The plugin name bytes.</param>
    private sealed class ByteNamedPlugin(byte[] name) : IPlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => name;
    }

    /// <summary>Provides a different type with the same visible name as another fixture plugin.</summary>
    private sealed class SecondaryPlugin : IPlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "local|é"u8;
    }
}
