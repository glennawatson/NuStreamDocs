// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Optimize;

/// <summary>Kinds of output asset that <see cref="AssetMinifyPlugin"/> minifies.</summary>
internal enum AssetKind
{
    /// <summary>Not minified.</summary>
    None = 0,

    /// <summary>A CSS file.</summary>
    Stylesheet = 1,

    /// <summary>A JavaScript file.</summary>
    Script = 2,
}
