// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Lunr;

/// <summary>Provides the vendored <c>lunr.min.js</c> bundle from embedded resources.</summary>
internal static class LunrAssets
{
    /// <summary>The pinned upstream Lunr version — kept in sync with the bytes embedded under <c>Assets/lunr.min.js</c>.</summary>
    public const string PinnedVersion = "2.3.9";

    /// <summary>Embedded-resource identifier for the vendored Lunr bundle.</summary>
    private const string LunrResourceName = "NuStreamDocs.Search.Lunr.Assets.lunr.min.js";

    /// <summary>Cached bytes of the Lunr bundle; lazily loaded on first read.</summary>
    private static byte[]? _cached;

    /// <summary>Gets the UTF-8 bytes of the vendored Lunr runtime.</summary>
    /// <returns>Bytes of <c>lunr.min.js</c>.</returns>
    /// <exception cref="InvalidOperationException">When the embedded resource is missing — should be impossible at run time.</exception>
    internal static byte[] LunrMinJsBytes() => _cached ??= ReadEmbeddedResource(LunrResourceName);

    /// <summary>Reads <paramref name="name"/> from this assembly's manifest resources.</summary>
    /// <param name="name">Embedded-resource identifier.</param>
    /// <returns>Resource bytes.</returns>
    /// <exception cref="InvalidOperationException">The requested resource is missing from the assembly.</exception>
    internal static byte[] ReadEmbeddedResource(ApiCompatString name)
    {
        var asm = typeof(LunrAssets).Assembly;
        using var stream = asm.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException(BuildResourceNotFoundMessage(asm, name));
        using MemoryStream sink = new();
        stream.CopyTo(sink);
        return sink.ToArray();
    }

    /// <summary>Describes a missing Lunr resource and lists the available resources.</summary>
    /// <param name="asm">Assembly that declares the Lunr resources.</param>
    /// <param name="name">Missing resource identifier.</param>
    /// <returns>Composed message.</returns>
    private static ApiCompatString BuildResourceNotFoundMessage(Assembly asm, ApiCompatString name)
    {
        var resourceNames = asm.GetManifestResourceNames();
        var available = string.Join(", ", resourceNames);
        return StringCompose.Concat(
            "Embedded resource '",
            name,
            "' not found in ",
            asm.GetName().Name!,
            StringCompose.Concat(". Available: ", available));
    }
}
