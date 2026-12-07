// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;

namespace NuStreamDocs.CSharpApiGenerator;

/// <summary>Builder extension that registers the C# reference plugin.</summary>
public static class DocBuilderCSharpApiGeneratorExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Registers <see cref="CSharpApiGeneratorPlugin"/> with the supplied options.</summary>
        /// <param name="options">Generator options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseCSharpApiGenerator(CSharpApiGeneratorOptions options) =>
            builder.UsePlugin(new CSharpApiGeneratorPlugin(options));

        /// <summary>Registers <see cref="CSharpApiGeneratorPlugin"/> with options and a logger.</summary>
        /// <param name="options">Generator options.</param>
        /// <param name="logger">Logger.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseCSharpApiGenerator(
            CSharpApiGeneratorOptions options,
            ILogger logger) => builder.UsePlugin(new CSharpApiGeneratorPlugin(options, logger));

        /// <summary>Registers <see cref="CSharpApiGeneratorPlugin"/> in <see cref="CSharpApiGeneratorMode.Direct"/> regardless of the supplied options' mode.</summary>
        /// <param name="options">Generator options. The plugin uses direct extraction without changing these options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseCSharpApiGeneratorDirect(CSharpApiGeneratorOptions options) =>
            builder.UsePlugin(new CSharpApiGeneratorPlugin(options, NullLogger.Instance, CSharpApiGeneratorMode.Direct));
    }
}
