// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;

namespace NuStreamDocs.Analytics;

/// <summary>Builder extensions that register <see cref="AnalyticsPlugin"/>.</summary>
public static class DocBuilderAnalyticsExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to configure.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Adds an analytics service with the supplied options.</summary>
        /// <param name="options">Plugin options.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseAnalytics(AnalyticsOptions options) => builder.UsePlugin(new AnalyticsPlugin(options));

        /// <summary>Adds Cloudflare Web Analytics.</summary>
        /// <param name="token">UTF-8 beacon token from the Cloudflare dashboard.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseCloudflareWebAnalytics(ReadOnlySpan<byte> token) =>
            builder.UseAnalytics(new(AnalyticsProvider.CloudflareWebAnalytics, token.ToArray()));

        /// <summary>Adds Google Analytics 4.</summary>
        /// <param name="measurementId">UTF-8 measurement ID, such as <c>G-XXXXXXXXXX</c>.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseGoogleAnalytics(ReadOnlySpan<byte> measurementId) =>
            builder.UseAnalytics(new(AnalyticsProvider.GoogleAnalytics, measurementId.ToArray()));

        /// <summary>Adds Plausible Analytics using plausible.io.</summary>
        /// <param name="domain">UTF-8 site domain as registered in Plausible.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UsePlausible(ReadOnlySpan<byte> domain) =>
            builder.UseAnalytics(new(AnalyticsProvider.Plausible, domain.ToArray()));

        /// <summary>Adds Plausible Analytics from a self-hosted or proxied script.</summary>
        /// <param name="domain">UTF-8 site domain as registered in Plausible.</param>
        /// <param name="scriptUrl">UTF-8 address of the Plausible script.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UsePlausible(ReadOnlySpan<byte> domain, ReadOnlySpan<byte> scriptUrl) =>
            builder.UseAnalytics(new(AnalyticsProvider.Plausible, domain.ToArray(), scriptUrl.ToArray()));

        /// <summary>Adds Umami using Umami Cloud.</summary>
        /// <param name="websiteId">UTF-8 website ID from the Umami dashboard.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseUmami(ReadOnlySpan<byte> websiteId) =>
            builder.UseAnalytics(new(AnalyticsProvider.Umami, websiteId.ToArray()));

        /// <summary>Adds Umami from a self-hosted server.</summary>
        /// <param name="websiteId">UTF-8 website ID from the Umami dashboard.</param>
        /// <param name="scriptUrl">UTF-8 address of the Umami script.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseUmami(ReadOnlySpan<byte> websiteId, ReadOnlySpan<byte> scriptUrl) =>
            builder.UseAnalytics(new(AnalyticsProvider.Umami, websiteId.ToArray(), scriptUrl.ToArray()));

        /// <summary>Adds Fathom Analytics.</summary>
        /// <param name="siteId">UTF-8 site ID from the Fathom dashboard.</param>
        /// <returns>The builder for chaining.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DocBuilder UseFathom(ReadOnlySpan<byte> siteId) =>
            builder.UseAnalytics(new(AnalyticsProvider.Fathom, siteId.ToArray()));
    }
}
