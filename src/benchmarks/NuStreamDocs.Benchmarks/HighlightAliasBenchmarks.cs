// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Highlight;
using NuStreamDocs.Highlight.Languages.Misc;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures registry construction separately from lookup with and without overrides.</summary>
[DebuggerDisplay("Highlight alias registration")]
[ShortRunJob]
[MemoryDiagnoser]
public class HighlightAliasBenchmarks
{
    /// <summary>One new name, in a bucket occupied by built-ins.</summary>
    private readonly LexerNameValue[] _single = [new([.. "MyLang"u8], PassThroughLexer.Instance)];

    /// <summary>String assignments including a duplicate and a built-in override.</summary>
    private readonly (string Alias, Lexer Lexer)[] _strings =
        [("CSHARP", PassThroughLexer.Instance), ("MyLang", PassThroughLexer.Instance), ("MYLANG", PassThroughLexer.Instance)];

    /// <summary>Options whose byte assignments remain owned by the caller.</summary>
    private HighlightOptions _options = null!;

    /// <summary>Custom registry used repeatedly in the lookup cases.</summary>
    private LexerRegistry _registry = null!;

    /// <summary>Constructs reusable inputs outside the measured windows.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _options = HighlightOptions.CreateFromStringLexers(_strings);
        _registry = LexerRegistry.Build(_options.ExtraLexers);
    }

    /// <summary>Constructs a registry with one new alias.</summary>
    /// <returns>The registry.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public LexerRegistry SingleByteAlias() => LexerRegistry.Build(_single);

    /// <summary>Constructs a registry directly from strings.</summary>
    /// <returns>The registry.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public LexerRegistry StringAliases() => LexerRegistry.CreateFromStringLexers(_strings);

    /// <summary>Constructs options with owned, normalized aliases.</summary>
    /// <returns>The options.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public HighlightOptions StringOptions() => HighlightOptions.CreateFromStringLexers(_strings);

    /// <summary>Constructs a plugin from existing options.</summary>
    /// <returns>The plugin.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public HighlightPlugin PluginFromOptions() => new(_options);

    /// <summary>Looks up a newly registered alias.</summary>
    /// <returns>Whether the alias resolves.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool CustomHit() => _registry.TryGet("myLANG"u8, out _);

    /// <summary>Looks up an overridden built-in alias.</summary>
    /// <returns>Whether the alias resolves.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool OverrideHit() => _registry.TryGet("cSharp"u8, out _);

    /// <summary>Looks up an unchanged built-in sharing a bucket with a custom alias.</summary>
    /// <returns>Whether the alias resolves.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool BuiltInHit() => _registry.TryGet("pYThon"u8, out _);

    /// <summary>Checks an absent alias in the same bucket as the override.</summary>
    /// <returns>Whether the alias resolves.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool Miss() => _registry.TryGet("noLang"u8, out _);

    /// <summary>Looks up a built-in that shares a primary index with a custom name.</summary>
    /// <returns>Whether the alias resolves.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool CollidingBuiltInHit() => _registry.TryGet("r"u8, out _);

    /// <summary>Checks a near miss sharing its length and five leading letters with an override.</summary>
    /// <returns>Whether the alias resolves.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool CollidingMiss() => _registry.TryGet("cshare"u8, out _);
}
