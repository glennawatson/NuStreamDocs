// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Analytics;

/// <summary>Configuration for <see cref="AnalyticsPlugin"/>.</summary>
/// <param name="Provider">The analytics service.</param>
/// <param name="SiteId">UTF-8 identifier the service gives the site; see <see cref="AnalyticsProvider"/> for what each service expects.</param>
/// <param name="ScriptUrl">UTF-8 address of the tracking script, for a self-hosted Plausible or Umami server or a proxied script. Empty uses the service's own address.</param>
[System.Diagnostics.DebuggerDisplay("AnalyticsOptions: {ToString(),nq}")]
public sealed record AnalyticsOptions(AnalyticsProvider Provider, byte[] SiteId, byte[] ScriptUrl)
{
    /// <summary>Initializes a new instance of the <see cref="AnalyticsOptions"/> class that loads the service's own script.</summary>
    /// <param name="provider">The analytics service.</param>
    /// <param name="siteId">UTF-8 identifier the service gives the site.</param>
    public AnalyticsOptions(AnalyticsProvider provider, byte[] siteId)
        : this(provider, siteId, [])
    {
    }

    /// <summary>Gets or sets one UTF-8 integrity hash for the explicitly configured, immutable script URL.</summary>
    /// <remarks>Cloudflare's standard manual beacon URL does not support pinning.</remarks>
    public byte[] ScriptIntegrity { get; init; } = [];
}
