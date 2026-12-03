// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Analytics;

/// <summary>The web analytics services <see cref="AnalyticsPlugin"/> can add to a site.</summary>
public enum AnalyticsProvider
{
    /// <summary>Cloudflare Web Analytics. The site ID is the beacon token from the Cloudflare dashboard.</summary>
    CloudflareWebAnalytics = 0,

    /// <summary>Google Analytics 4. The site ID is the measurement ID, such as <c>G-XXXXXXXXXX</c>.</summary>
    GoogleAnalytics = 1,

    /// <summary>Plausible Analytics. The site ID is the site's domain, or several domains separated by commas.</summary>
    Plausible = 2,

    /// <summary>Umami. The site ID is the website ID from the Umami dashboard.</summary>
    Umami = 3,

    /// <summary>Fathom Analytics. The site ID is the site ID from the Fathom dashboard.</summary>
    Fathom = 4,
}
