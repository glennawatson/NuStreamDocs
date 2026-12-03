// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Plugins;

namespace NuStreamDocs.Theme.IntegrationTests;

/// <summary>A search plugin with no engine, so a theme test can register one without the search packages.</summary>
internal sealed class SearchUiProviderPlugin : ISearchUiProvider
{
    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "search-ui-provider"u8;
}
