// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Tags;

/// <summary>Configuration for <see cref="TagsPlugin"/>.</summary>
/// <param name="OutputSubdirectory">Subdirectory under the site root where tag pages are written; an empty value publishes at the root. The default is <c>tags</c>.</param>
/// <param name="IndexFileName">File name of the all-tags landing page (e.g. <c>index.html</c>).</param>
[System.Diagnostics.DebuggerDisplay("TagsOptions: {ToString(),nq}")]
public readonly record struct TagsOptions(
    PathSegment OutputSubdirectory,
    FilePath IndexFileName)
{
    /// <summary>Gets the default option set (<c>tags/index.html</c>).</summary>
    public static TagsOptions Default { get; } = new("tags", "index.html");

    /// <summary>Rejects absolute paths or traversal in the relative tags folder and landing filename.</summary>
    /// <exception cref="ArgumentException">The index name is a path or the output folder is not relative.</exception>
    internal void Validate()
    {
        var name = IndexFileName.AsSpan();
        if (name is "." or ".." || name.IndexOfAny("/\\:\0") >= 0)
        {
            throw new ArgumentException("Expected a filename, not a path.", nameof(IndexFileName));
        }

        var folder = OutputSubdirectory.Value.AsSpan();
        if (folder.IsEmpty)
        {
            return;
        }

        foreach (var range in folder.Split('/'))
        {
            var part = folder[range];
            if (part.IsEmpty || part is "." or ".." || part.IndexOfAny('\\', ':', '\0') >= 0)
            {
                throw new ArgumentException("Expected a relative output directory.", nameof(OutputSubdirectory));
            }
        }
    }
}
