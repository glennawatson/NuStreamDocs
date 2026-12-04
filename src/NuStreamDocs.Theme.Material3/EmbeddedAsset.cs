// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Theme.Common;

namespace NuStreamDocs.Theme.Material3;

/// <summary>Loads Material 3 theme assets out of the assembly's embedded-resource table.</summary>
internal static class EmbeddedAsset
{
    /// <summary>Root namespace prefix MSBuild prepends to every embedded resource.</summary>
    private const string ResourcePrefix = "NuStreamDocs.Theme.Material3.";

    /// <summary>The owning assembly; resources live alongside this type.</summary>
    private static readonly Assembly Owning = typeof(EmbeddedAsset).Assembly;

    /// <summary>Reads <paramref name="relativePath"/> as a UTF-8 byte array.</summary>
    /// <param name="relativePath">Forward-slashed path under <c>Templates/</c>.</param>
    /// <returns>The asset bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] ReadBytes(in FilePath relativePath) =>
        EmbeddedAssetLoader.ReadBytes(Owning, ResourcePrefix, relativePath);

    /// <summary>Translates a folder-path asset key to the MSBuild manifest resource name as UTF-8 bytes.</summary>
    /// <param name="relativePath">Forward-slashed path under <c>Templates/</c>.</param>
    /// <returns>The fully-qualified manifest resource name as UTF-8 bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] ToResourceName(in FilePath relativePath) =>
        EmbeddedAssetLoader.ToResourceName(ResourcePrefix, relativePath);

    /// <summary>Reads an optional embedded theme asset.</summary>
    /// <param name="relativePath">Forward-slashed path under <c>Templates/</c>.</param>
    /// <returns>The asset bytes, or null if the theme does not ship the asset.</returns>
    internal static byte[]? TryReadBytes(in FilePath relativePath)
    {
        try
        {
            return ReadBytes(relativePath);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
