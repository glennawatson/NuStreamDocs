// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;

namespace NuStreamDocs.ReadingTime;

/// <summary>Builder extension that registers <see cref="ReadingTimePlugin"/>.</summary>
public static class DocBuilderReadingTimeExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Registers the reading-time plugin with default options.</summary>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseReadingTime() => builder.UsePlugin(new ReadingTimePlugin());

        /// <summary>Registers the reading-time plugin with the supplied options.</summary>
        /// <param name="options">Plugin options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseReadingTime(ReadingTimeOptions options) =>
            builder.UsePlugin(new ReadingTimePlugin(options));
    }
}
