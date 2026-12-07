// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using NuStreamDocs.Highlight;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the first built-in lexer lookup in a new worker process per observation.</summary>
[DebuggerDisplay("First built-in lexer lookup")]
[SimpleJob(RunStrategy.ColdStart, launchCount: 5, warmupCount: 0, iterationCount: 1, invocationCount: 1)]
public class HighlightFirstUseBenchmarks
{
    /// <summary>Initializes the default registry and looks up the JavaScript lexer.</summary>
    /// <returns>Whether the built-in lexer was found.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool InitializeAndFindLexer() => LexerRegistry.Default.TryGet("javascript"u8, out _);
}
