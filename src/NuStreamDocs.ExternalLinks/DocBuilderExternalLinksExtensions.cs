// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;

namespace NuStreamDocs.ExternalLinks;

/// <summary>Builder extension that registers <see cref="ExternalLinksPlugin"/>.</summary>
public static class DocBuilderExternalLinksExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Registers the external links plugin with default options.</summary>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseExternalLinks() => builder.UseExternalLinks(ExternalLinksOptions.Default);

        /// <summary>Registers the external links plugin with the supplied options.</summary>
        /// <param name="options">Plugin options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseExternalLinks(ExternalLinksOptions options) =>
            builder.UsePlugin(new ExternalLinksPlugin(options)).UsePlugin(new ExternalLinksStylesheetPruner());
    }
}
