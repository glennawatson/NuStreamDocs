# Analytics

**Package**: `NuStreamDocs.Analytics`

Adds a web analytics service's tracking script to the `<head>` of every page. Five services are built in:

| Service | Builder method | Site ID |
| --- | --- | --- |
| Cloudflare Web Analytics | `.UseCloudflareWebAnalytics(token)` | The beacon token from the Cloudflare dashboard. |
| Google Analytics 4 | `.UseGoogleAnalytics(measurementId)` | The measurement ID, such as `G-XXXXXXXXXX`. |
| Plausible | `.UsePlausible(domain)` | The site's domain. Separate several domains with commas. |
| Umami | `.UseUmami(websiteId)` | The website ID from the Umami dashboard. |
| Fathom | `.UseFathom(siteId)` | The site ID from the Fathom dashboard. |

```csharp
using NuStreamDocs.Analytics;

builder.UseCloudflareWebAnalytics("0123456789abcdef0123456789abcdef"u8);
```

## Cloudflare Web Analytics

`.UseCloudflareWebAnalytics(token)` embeds the beacon manually. NuStreamDocs rejects `ScriptIntegrity` for the standard beacon URL: [Cloudflare does not offer a versioned URL for manual embeds](https://developers.cloudflare.com/web-analytics/faq/#how-can-i-enforce-subresource-integrity-sri-with-the-js-beacon), so a fixed hash would block analytics after a script update.

On [Cloudflare Pages](https://developers.cloudflare.com/pages/how-to/web-analytics/) or another Cloudflare setup that supports automatic injection, enable Web Analytics in Cloudflare and omit `.UseCloudflareWebAnalytics(token)`. Cloudflare adds the beacon and keeps its integrity hash current. After deployment, check that the served HTML contains exactly one beacon script and that it has an `integrity` attribute.

With a Content Security Policy, allow `https://static.cloudflareinsights.com` in `script-src`. Set `connect-src` to allow `https://cloudflareinsights.com` for manual embedding or `'self'` for automatic injection.

## Self-hosted and proxied scripts

Plausible and Umami can run on your own server. Pass the script's address as the second argument:

```csharp
builder
    .UsePlausible("example.com"u8, "https://stats.example.com/js/script.js"u8)
    .UseUmami("1f2e3d4c-0000-0000-0000-000000000000"u8, "/stats/script.js"u8);
```

For any service, `UseAnalytics(new AnalyticsOptions(provider, siteId, scriptUrl))` does the same. The script address must start with `https://`, or with `/` for a script served from your own site.

## Pinning a script's contents

For a script whose bytes do not change at its URL, set `AnalyticsOptions.ScriptIntegrity` to the script's Subresource Integrity hash. Use one base64-encoded SHA-256, SHA-384 or SHA-512 hash, prefixed with `sha256-`, `sha384-` or `sha512-`.

Pinning requires an explicit script URL. For an HTTPS URL, the plugin adds `crossorigin="anonymous"`, so the script host must allow cross-origin requests from your site. Leave integrity unset for a provider URL that updates in place: the browser blocks the script if its contents change.

## Using more than one service

Each service registers its own plugin, so you can add more than one. For example, keep Cloudflare Web Analytics while you try Plausible.

## Safety checks

The plugin checks its settings when you register it:

- A site ID may contain only letters, digits, `-`, `_`, `.` and `,`. Anything else throws an `ArgumentException`, so a mistyped ID cannot inject markup into every page.
- A script address must be `https://` or site-relative. Plain `http://`, protocol-relative `//` and `javascript:` addresses are rejected.

## With other plugins

- **Instant navigation.** Every built-in service follows client-side page changes itself, so pages loaded without a full reload are still counted.
- **Privacy.** `NuStreamDocs.Privacy` leaves the five services' script hosts alone by default, so their scripts stay external and up to date.
- **Content Security Policy.** With `NuStreamDocs.Csp`, the inline Google Analytics script is hashed automatically. Allow the service's script host in `script-src` and its reporting endpoint in `connect-src`.
