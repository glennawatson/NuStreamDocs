// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;

namespace NuStreamDocs.Feedback;

/// <summary>Builder extension that registers <see cref="FeedbackPlugin"/>.</summary>
public static class DocBuilderFeedbackExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Registers the page feedback widget with default options.</summary>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseFeedback() => builder.UsePlugin(new FeedbackPlugin());

        /// <summary>Registers the page feedback widget with the supplied options.</summary>
        /// <param name="options">Plugin options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseFeedback(FeedbackOptions options) =>
            builder.UsePlugin(new FeedbackPlugin(options));
    }
}
