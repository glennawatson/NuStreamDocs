// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Highlight.Languages.CFamily;
using NuStreamDocs.Highlight.Languages.Misc;
using NuStreamDocs.Highlight.Languages.Scripting;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Behavior + boundary tests for <c>LexerRegistry</c> construction and lookup.</summary>
public class LexerRegistryTests
{
    /// <summary>Alias for an alternate custom lexer.</summary>
    private const string AlternateLanguage = "vibescript";

    /// <summary>Alias for a custom lexer.</summary>
    private const string CustomLanguage = "brainfuck";

    /// <summary>Built-in alias used by the model.</summary>
    private const string CSharp = "csharp";

    /// <summary>Public factory argument holding alias assignments.</summary>
    private const string ExtraParameter = "extra";

    /// <summary>Gets the built-in C# alias.</summary>
    private static ReadOnlySpan<byte> CSharpBytes => "csharp"u8;

    /// <summary>Gets the alternate custom lexer alias.</summary>
    private static ReadOnlySpan<byte> AlternateLanguageBytes => "vibescript"u8;

    /// <summary>Gets the custom lexer alias.</summary>
    private static ReadOnlySpan<byte> CustomLanguageBytes => "brainfuck"u8;

    /// <summary>The built-in registry resolves a representative built-in alias byte-shaped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultResolvesBuiltInAliasFromBytes()
    {
        var registry = LexerRegistry.Build();
        await Assert.That(registry).IsSameReferenceAs(LexerRegistry.Default);
        var ok = registry.TryGet(CSharpBytes, out var lexer);
        await Assert.That(ok).IsTrue();
        await Assert.That(lexer).IsNotNull();
    }

    /// <summary>Lookup folds ASCII case so <c>"CSharp"</c> hits the same entry as <c>"csharp"</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultLookupIsCaseInsensitive()
    {
        var ok = LexerRegistry.Default.TryGet("CSharp"u8, out var lexer);
        await Assert.That(ok).IsTrue();
        await Assert.That(lexer).IsNotNull();
    }

    /// <summary>Unknown alias misses without throwing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownAliasMisses()
    {
        var ok = LexerRegistry.Default.TryGet("not-a-real-language"u8, out var lexer);
        await Assert.That(ok).IsFalse();
        await Assert.That(lexer).IsNull();
    }

    /// <summary>An empty alias misses regardless of registry contents.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyAliasMisses()
    {
        var ok = LexerRegistry.Default.TryGet(default, out var lexer);
        await Assert.That(ok).IsFalse();
        await Assert.That(lexer).IsNull();
    }

    /// <summary>Aliases longer than the longest registered key miss without an out-of-bounds probe.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LongAliasMissesCleanly()
    {
        const int OversizedAliasLength = 256;
        var oversized = new string('a', OversizedAliasLength);
        var ok = LexerRegistry.Default.TryGet(Encoding.UTF8.GetBytes(oversized), out _);
        await Assert.That(ok).IsFalse();
    }

    /// <summary>Registration counts UTF-8 bytes rather than UTF-16 characters for its alias limit.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RegistrationRejectsAliasesAtTheByteLimit()
    {
        const int MaximumAliasBytes = 63;
        const int MultibyteCharacters = 32;
        var withinLimit = new string('a', MaximumAliasBytes);
        var registry = LexerRegistry.CreateFromStringLexers((withinLimit, PassThroughLexer.Instance));
        await Assert.That(registry.TryGet(Encoding.UTF8.GetBytes(withinLimit), out var lexer)).IsTrue();
        await Assert.That(lexer).IsEqualTo(PassThroughLexer.Instance);

        var aboveLimit = new string('é', MultibyteCharacters);
        var error = await Assert.That(() => LexerRegistry.CreateFromStringLexers((aboveLimit, PassThroughLexer.Instance)))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(error!.ParamName).IsEqualTo(ExtraParameter);

        var encoded = new LexerNameValue(Encoding.UTF8.GetBytes(aboveLimit), PassThroughLexer.Instance);
        var byteError = await Assert.That(() => LexerRegistry.Build(encoded)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(byteError!.ParamName).IsEqualTo(ExtraParameter);
    }

    /// <summary><see cref="LexerRegistry.CreateFromStringLexers"/> registers every supplied pair on top of the built-ins.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CreateFromStringLexersRegistersExtras()
    {
        var registry = LexerRegistry.CreateFromStringLexers(
            (CustomLanguage, PassThroughLexer.Instance),
            (AlternateLanguage, JavaScriptLexer.Instance));

        await Assert.That(registry.TryGet(CustomLanguageBytes, out var bf)).IsTrue();
        await Assert.That(bf).IsEqualTo(PassThroughLexer.Instance);

        await Assert.That(registry.TryGet(AlternateLanguageBytes, out var vibe)).IsTrue();
        await Assert.That(vibe).IsEqualTo(JavaScriptLexer.Instance);
    }

    /// <summary><see cref="LexerRegistry.CreateFromStringLexers"/> still resolves the built-ins it didn't override.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CreateFromStringLexersKeepsBuiltIns()
    {
        // Each pair shares its first byte and length, as do the two lookup keys with their respective pair.
        var registry = LexerRegistry.CreateFromStringLexers(
            ("custom", PassThroughLexer.Instance),
            ("cobalt", JavaScriptLexer.Instance),
            ("zed-one", PassThroughLexer.Instance),
            ("zed-two", JavaScriptLexer.Instance));
        await Assert.That(registry.TryGet(CSharpBytes, out var cs)).IsTrue();
        await Assert.That(cs).IsSameReferenceAs(CSharpLexer.Instance);
        await Assert.That(registry.TryGet("zed-new"u8, out var unknown)).IsFalse();
        await Assert.That(unknown).IsNull();
    }

    /// <summary>Extras supplied with mixed-case names are matched case-insensitively against lowercase probes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CreateFromStringLexersFoldsAsciiCase()
    {
        var registry = LexerRegistry.CreateFromStringLexers(("BrainFuck", PassThroughLexer.Instance));
        await Assert.That(registry.TryGet(CustomLanguageBytes, out var bf)).IsTrue();
        await Assert.That(bf).IsEqualTo(PassThroughLexer.Instance);
        await Assert.That(registry.TryGet("BRAINFUCK"u8, out var upper)).IsTrue();
        await Assert.That(upper).IsEqualTo(PassThroughLexer.Instance);
    }

    /// <summary>A later override with the same id wins.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CreateFromStringLexersLastWriteWins()
    {
        var registry = LexerRegistry.CreateFromStringLexers(
            (CustomLanguage, PassThroughLexer.Instance),
            (CustomLanguage, JavaScriptLexer.Instance));

        await Assert.That(registry.TryGet(CustomLanguageBytes, out var lexer)).IsTrue();
        await Assert.That(lexer).IsEqualTo(JavaScriptLexer.Instance);
    }

    /// <summary>Empty pair array throws <see cref="ArgumentOutOfRangeException"/> — the byte-keyed path expects at least one entry.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CreateFromStringLexersEmptyThrows() =>
        await Assert.That(static () => LexerRegistry.CreateFromStringLexers())
            .Throws<ArgumentOutOfRangeException>();

    /// <summary>The byte-keyed <see cref="LexerRegistry.Build(LexerNameValue[])"/> overload accepts pre-encoded entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildAcceptsPreEncodedEntries()
    {
        LexerNameValue[] entries =
        [
            new([.. AlternateLanguageBytes], PassThroughLexer.Instance)
        ];
        var registry = LexerRegistry.Build(entries);
        await Assert.That(registry.TryGet(AlternateLanguageBytes, out var lexer)).IsTrue();
        await Assert.That(lexer).IsEqualTo(PassThroughLexer.Instance);
    }

    /// <summary>Both string factories identify their null argument by its public name.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task StringFactoriesRejectNullArrays()
    {
        var registry = await Assert.That(static () => LexerRegistry.CreateFromStringLexers(null!)).Throws<ArgumentNullException>();
        var options = await Assert.That(static () => HighlightOptions.CreateFromStringLexers(null!)).Throws<ArgumentNullException>();
        await Assert.That(registry!.ParamName).IsEqualTo(ExtraParameter);
        await Assert.That(options!.ParamName).IsEqualTo(ExtraParameter);
    }

    /// <summary>Mixed alias assignments resolve and render from a private last-write-wins snapshot.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task AliasRegistrationsMatchSnapshotModel(CancellationToken cancellationToken)
    {
        const int MaximumBytes = 63;
        const int MaximumAssignments = 12;
        const int Samples = 192;
        (string Name, string Folded)[] names =
        [
            ("CSHARP", CSharp), (CSharp, CSharp), ("Text", "text"), ("Xé", "xé"), ("XÉ", "xÉ"),
            ("Alias", "alias"), ("aLIAS", "alias"), (string.Empty, string.Empty),
            (new string('Z', MaximumBytes), new string('z', MaximumBytes)),
        ];
        var generator = Gen.Select(Gen.OneOf(names), Gen.Bool).Array[1, MaximumAssignments];
        await generator.SampleAsync(
            async entries =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Dictionary<string, Lexer> expected = [with(StringComparer.Ordinal)];
                expected[CSharp] = CSharpLexer.Instance;
                expected["text"] = PassThroughLexer.Instance;
                var strings = new (string Name, Lexer Lexer)[entries.Length];
                var bytes = new LexerNameValue[entries.Length];
                for (var i = 0; i < entries.Length; i++)
                {
                    var ((name, folded), highlight) = entries[i];
                    var lexer = highlight ? CSharpLexer.Instance : PassThroughLexer.Instance;
                    expected[folded] = lexer;
                    strings[i] = (name, lexer);
                    bytes[i] = new(Encoding.UTF8.GetBytes(name), lexer);
                }

                var encoded = HighlightOptions.CreateFromStringLexers(strings);
                var fromStrings = LexerRegistry.CreateFromStringLexers(strings);
                var fromBytes = LexerRegistry.Build(bytes);
                HighlightPlugin plugin = new(encoded with { ExtraLexers = bytes, WrapInHighlightDiv = false });
                for (var i = 0; i < bytes.Length; i++)
                {
                    await Assert.That(Encoding.UTF8.GetString(encoded.ExtraLexers[i].LanguageId)).IsEqualTo(entries[i].Item1.Folded);
                    bytes[i].LanguageId.AsSpan().Fill((byte)'!');
                    bytes[i] = default;
                }

                foreach (var (name, folded) in names)
                {
                    var query = Encoding.UTF8.GetBytes(name);
                    var found = expected.TryGetValue(folded, out var wanted);
                    await Assert.That(fromBytes.TryGet(query, out var byteResult)).IsEqualTo(found);
                    await Assert.That(ReferenceEquals(byteResult, wanted)).IsTrue();
                    await Assert.That(fromStrings.TryGet(query, out var stringResult)).IsEqualTo(found);
                    await Assert.That(ReferenceEquals(stringResult, wanted)).IsTrue();
                    if (name.Length == 0)
                    {
                        continue;
                    }

                    await Assert.That(RendersCSharp(plugin, name)).IsEqualTo(ReferenceEquals(wanted, CSharpLexer.Instance));
                }

                await Assert.That(LexerRegistry.Default.TryGet(CSharpBytes, out var unchanged)).IsTrue();
                await Assert.That(ReferenceEquals(unchanged, CSharpLexer.Instance)).IsTrue();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Independent byte registrations fold ASCII letters without decoding arbitrary bytes.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RawAliasOwnershipAndCaseMatchByteModel(CancellationToken cancellationToken)
    {
        const int MaximumLength = 63;
        const int Samples = 192;
        await Gen.Byte.Array[0, MaximumLength].SampleAsync(
            async alias =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var query = (byte[])alias.Clone();
                for (var i = 0; i < query.Length; i++)
                {
                    if (query[i] is >= (byte)'a' and <= (byte)'z')
                    {
                        query[i] = (byte)(query[i] - ('a' - 'A'));
                    }
                }

                var first = LexerRegistry.Build(new LexerNameValue(alias, CSharpLexer.Instance));
                var second = LexerRegistry.Build(new LexerNameValue(alias, PassThroughLexer.Instance));
                alias.AsSpan().Fill(byte.MaxValue);
                await Assert.That(first.TryGet(query, out var firstValue)).IsTrue();
                await Assert.That(ReferenceEquals(firstValue, CSharpLexer.Instance)).IsTrue();
                await Assert.That(second.TryGet(query, out var secondValue)).IsTrue();
                await Assert.That(ReferenceEquals(secondValue, PassThroughLexer.Instance)).IsTrue();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Renders a labeled block and checks for the C# type token.</summary>
    /// <param name="plugin">Configured plugin.</param>
    /// <param name="name">Language label.</param>
    /// <returns>Whether the block was rendered by the C# lexer.</returns>
    private static bool RendersCSharp(HighlightPlugin plugin, string name)
    {
        var html = Encoding.UTF8.GetBytes($"<pre><code class=\"language-{name}\">int value;</code></pre>");
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new("alias.md", default, html, output);
        plugin.PostRender(in context);
        return output.WrittenSpan.IndexOf("<span class=\"kt\">int</span>"u8) >= 0;
    }
}
