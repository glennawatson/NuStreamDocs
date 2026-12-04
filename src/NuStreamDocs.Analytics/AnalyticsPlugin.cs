// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Analytics;

/// <summary>Adds a web analytics service's tracking script to the head of every page.</summary>
/// <remarks>
/// Each provider's script follows client-side page changes itself, so pages loaded by instant navigation are counted
/// without extra wiring. When the site also uses the CSP plugin, add the script's host to <c>script-src</c>, and for
/// Google Analytics and Cloudflare also to <c>connect-src</c>.
/// </remarks>
[System.Diagnostics.DebuggerDisplay("AnalyticsPlugin: {_options.Provider}")]
public sealed class AnalyticsPlugin : IPlugin, IHeadExtraProvider
{
    /// <summary>Configured options.</summary>
    private readonly AnalyticsOptions _options;

    /// <summary>Initializes a new instance of the <see cref="AnalyticsPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    /// <exception cref="ArgumentException">The site ID, script URL or integrity hash is not valid.</exception>
    public AnalyticsPlugin(AnalyticsOptions options)
    {
        AnalyticsScriptWriter.Validate(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => AnalyticsScriptWriter.PluginName(_options.Provider);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => AnalyticsScriptWriter.Write(_options, writer);
}
