// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures writing the ordered blog navigation list.</summary>
[DebuggerDisplay("BlogPagesFileBenchmarks: PostCount={PostCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class BlogPagesFileBenchmarks
{
    /// <summary>Posts in the order their paths are written.</summary>
    private BlogPost[] _posts = [];

    /// <summary>Reusable output with space for the complete list.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of paths written to the navigation list.</summary>
    [Params(10, 100, 500)]
    public int PostCount { get; set; }

    /// <summary>Creates dated post paths and reserves output space for the reused-writer case.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _posts = new BlogPost[PostCount];
        for (var index = 0; index < _posts.Length; index++)
        {
            FilePath path = StringCompose.ConcatInt("guide/2026-01-01-post-", index, ".md");
            _posts[index] = new(path, [], [], [], [], [], [], default, [], []);
        }

        _output = new(BlogPagesFileEmitter.Render(_posts).Length);
    }

    /// <summary>Writes the navigation list into the caller's existing writer.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public int WriteIntoExistingWriter()
    {
        _output.ResetWrittenCount();
        BlogPagesFileEmitter.Write(_output, _posts);
        return _output.WrittenCount;
    }

    /// <summary>Renders the navigation list as an owned array.</summary>
    /// <returns>Rendered UTF-8 bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public byte[] RenderOwnedOutput() => BlogPagesFileEmitter.Render(_posts);
}
