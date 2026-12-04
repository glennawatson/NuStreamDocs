// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Links;

namespace NuStreamDocs.Nav;

/// <summary>One node in the rendered navigation tree.</summary>
internal sealed class NavNode
{
    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class from already-encoded title bytes.</summary>
    /// <param name="title">Pre-encoded UTF-8 title bytes; ownership transfers to the node.</param>
    /// <param name="relativePath">Source-relative path (file) or directory path (section).</param>
    /// <param name="isSection">True when this node is a section rather than a page.</param>
    /// <param name="children">Pre-sized child array; empty for leaf pages.</param>
    /// <param name="indexPath">Source-relative path of the section's promoted index page (e.g. <c>guide/index.md</c>); empty when the section has no index landing page.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    public NavNode(
        byte[] title,
        in FilePath relativePath,
        bool isSection,
        NavNode[] children,
        in FilePath indexPath,
        bool useDirectoryUrls)
        : this(
            title,
            relativePath,
            isSection,
            children,
            indexPath,
            ServedUrlBytes.FromPath(relativePath, useDirectoryUrls),
            ServedUrlBytes.FromPath(indexPath, useDirectoryUrls))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class.</summary>
    /// <param name="title">Display title.</param>
    /// <param name="relativePath">Source-relative path (file) or directory path (section).</param>
    /// <param name="isSection">True when this node is a section rather than a page.</param>
    /// <param name="children">Pre-sized child array; empty for leaf pages.</param>
    /// <param name="indexPath">Source-relative path of the section's promoted index page (e.g. <c>guide/index.md</c>); empty when the section has no index landing page.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    public NavNode(
        string title,
        in FilePath relativePath,
        bool isSection,
        NavNode[] children,
        in FilePath indexPath,
        bool useDirectoryUrls)
        : this(
            string.IsNullOrEmpty(title) ? [] : Encoding.UTF8.GetBytes(title),
            relativePath,
            isSection,
            children,
            indexPath,
            useDirectoryUrls)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class.</summary>
    /// <param name="title">Display title.</param>
    /// <param name="relativePath">Source-relative path (file) or directory path (section).</param>
    /// <param name="isSection">True when this node is a section rather than a page.</param>
    /// <param name="children">Pre-sized child array; empty for leaf pages.</param>
    /// <param name="indexPath">Source-relative path of the section's promoted index page (e.g. <c>guide/index.md</c>); empty when the section has no index landing page.</param>
    public NavNode(string title, in FilePath relativePath, bool isSection, NavNode[] children, in FilePath indexPath)
        : this(title, relativePath, isSection, children, indexPath, false)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class without a promoted section index page.</summary>
    /// <param name="title">Display title.</param>
    /// <param name="relativePath">Source-relative path (file) or directory path (section).</param>
    /// <param name="isSection">True when this node is a section rather than a page.</param>
    /// <param name="children">Pre-sized child array; empty for leaf pages.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    public NavNode(string title, in FilePath relativePath, bool isSection, NavNode[] children, bool useDirectoryUrls)
        : this(title, relativePath, isSection, children, default, useDirectoryUrls)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class without a promoted section index page.</summary>
    /// <param name="title">Display title.</param>
    /// <param name="relativePath">Source-relative path (file) or directory path (section).</param>
    /// <param name="isSection">True when this node is a section rather than a page.</param>
    /// <param name="children">Pre-sized child array; empty for leaf pages.</param>
    public NavNode(string title, in FilePath relativePath, bool isSection, NavNode[] children)
        : this(title, relativePath, isSection, children, default, false)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class from already-encoded title bytes.</summary>
    /// <param name="title">Pre-encoded UTF-8 title bytes; ownership transfers to the node.</param>
    /// <param name="relativePath">Source-relative path (file) or directory path (section).</param>
    /// <param name="isSection">True when this node is a section rather than a page.</param>
    /// <param name="children">Pre-sized child array; empty for leaf pages.</param>
    /// <param name="useDirectoryUrls">True when the rendered site uses directory-style URLs.</param>
    public NavNode(byte[] title, in FilePath relativePath, bool isSection, NavNode[] children, bool useDirectoryUrls)
        : this(title, relativePath, isSection, children, default, useDirectoryUrls)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class from already-encoded title bytes.</summary>
    /// <param name="title">Pre-encoded UTF-8 title bytes; ownership transfers to the node.</param>
    /// <param name="relativePath">Source-relative path (file) or directory path (section).</param>
    /// <param name="isSection">True when this node is a section rather than a page.</param>
    /// <param name="children">Pre-sized child array; empty for leaf pages.</param>
    public NavNode(byte[] title, in FilePath relativePath, bool isSection, NavNode[] children)
        : this(title, relativePath, isSection, children, false)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NavNode"/> class with resolved links.</summary>
    /// <param name="title">Display title bytes.</param>
    /// <param name="relativePath">Source path or external URL.</param>
    /// <param name="isSection">True for section nodes.</param>
    /// <param name="children">Child nodes in navigation order.</param>
    /// <param name="indexPath">Landing page path for an indexed section.</param>
    /// <param name="relativeUrlBytes">Resolved URL bytes.</param>
    /// <param name="indexUrlBytes">Resolved landing page URL bytes.</param>
    private NavNode(
        byte[] title,
        in FilePath relativePath,
        bool isSection,
        NavNode[] children,
        in FilePath indexPath,
        byte[] relativeUrlBytes,
        byte[] indexUrlBytes)
    {
        Title = title;
        RelativePath = relativePath;
        IsSection = isSection;
        Children = children;
        IndexPath = indexPath;
        RelativeUrlBytes = relativeUrlBytes;
        IndexUrlBytes = indexUrlBytes;
    }

    /// <summary>Gets the UTF-8 display title bytes.</summary>
    public byte[] Title { get; }

    /// <summary>Gets the source-relative path of the underlying file (or section directory).</summary>
    public FilePath RelativePath { get; }

    /// <summary>Gets a value indicating whether this node represents a section (directory) rather than a page.</summary>
    public bool IsSection { get; }

    /// <summary>Gets the child nodes; empty array for leaves.</summary>
    public NavNode[] Children { get; }

    /// <summary>Gets the source-relative path of the section's promoted index page; empty when this is a leaf or the section has no <c>index.md</c>.</summary>
    public FilePath IndexPath { get; }

    /// <summary>Gets the parent section in the nav tree; null for the root and synthetic leaves built outside the tree.</summary>
    public NavNode? Parent { get; private set; }

    /// <summary>Gets the UTF-8 served URL for a local page or the unchanged URL for an external link.</summary>
    public byte[] RelativeUrlBytes { get; }

    /// <summary>Gets the UTF-8 page URL bytes derived from <see cref="IndexPath"/>; empty when this node has no promoted index page.</summary>
    public byte[] IndexUrlBytes { get; }

    /// <summary>Gets the explicit display order from front-matter <c>Order:</c>; <see cref="int.MaxValue"/> means "no explicit order" (fall back to alpha sort).</summary>
    public int Order { get; init; } = int.MaxValue;

    /// <summary>Creates a leaf pointing to an external web URL.</summary>
    /// <param name="title">Display title bytes.</param>
    /// <param name="path">External URL as it appears in the navigation source.</param>
    /// <param name="url">UTF-8 external URL bytes.</param>
    /// <returns>The external navigation leaf.</returns>
    internal static NavNode CreateExternalLeaf(byte[] title, in FilePath path, ReadOnlySpan<byte> url) =>
        new(title, path, false, [], default, url.ToArray(), []);

    /// <summary>Attaches <see cref="Parent"/> links for this node's subtree after construction.</summary>
    internal void AttachParents()
    {
        for (var i = 0; i < Children.Length; i++)
        {
            var child = Children[i];
            child.Parent = this;
            child.AttachParents();
        }
    }
}
