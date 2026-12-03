// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;

namespace NuStreamDocs.Components;

/// <summary>Registers <see cref="ComponentsPlugin"/> on a <see cref="DocBuilder"/>.</summary>
public static class DocBuilderComponentsExtensions
{
    /// <summary>Extension members for <see cref="DocBuilder"/>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Registers <see cref="ComponentsPlugin"/>, which turns card, pill, stat and timeline blocks into HTML.</summary>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseComponents() =>
            builder.UsePlugin(new ComponentsPlugin());
    }
}
