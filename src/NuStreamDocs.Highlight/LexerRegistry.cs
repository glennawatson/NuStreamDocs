// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Highlight.Languages.Asm;
using NuStreamDocs.Highlight.Languages.Build;
using NuStreamDocs.Highlight.Languages.CFamily;
using NuStreamDocs.Highlight.Languages.Data;
using NuStreamDocs.Highlight.Languages.Functional;
using NuStreamDocs.Highlight.Languages.Markup;
using NuStreamDocs.Highlight.Languages.Misc;
using NuStreamDocs.Highlight.Languages.Schema;
using NuStreamDocs.Highlight.Languages.Scripting;
using NuStreamDocs.Highlight.Languages.Stylesheet;

namespace NuStreamDocs.Highlight;

/// <summary>Language-alias → <see cref="Lexer"/> registry. Lookup is byte-keyed and ASCII-case-insensitive.</summary>
[System.Diagnostics.DebuggerDisplay("LexerRegistry: Custom buckets = {_customMask}")]
public sealed class LexerRegistry
{
    /// <summary>Exclusive upper bound on an alias's UTF-8 byte length.</summary>
    private const int MaxAliasLength = 64;

    /// <summary>Number of buckets indexed by length and the first byte.</summary>
    private const int BucketCount = 32;

    /// <summary>Alias buckets shared by all registries.</summary>
    private static readonly LexerNameValue[][] BuiltIns = CreateBuiltIns();

    /// <summary>Set bits indicate buckets with an explicit assignment.</summary>
    private readonly uint _customMask;

    /// <summary>Single assignment stored without an array.</summary>
    private readonly LexerNameValue _single;

    /// <summary>Multiple distinct assignments sorted by bucket.</summary>
    private readonly LexerNameValue[]? _custom;

    /// <summary>Initializes a new instance of the <see cref="LexerRegistry"/> class.</summary>
    /// <param name="customMask">Bits identifying custom buckets.</param>
    /// <param name="single">Single assignment, when present.</param>
    /// <param name="custom">Sorted assignments when more than one exists.</param>
    private LexerRegistry(uint customMask, in LexerNameValue single, LexerNameValue[]? custom)
    {
        _customMask = customMask;
        _single = single;
        _custom = custom;
    }

    /// <summary>Gets the default registry — every built-in language.</summary>
    public static LexerRegistry Default { get; } = new(0, default, null);

    /// <summary>Builds a registry containing the built-ins plus <paramref name="extra"/> from string-shaped <c>(LanguageId, Lexer)</c> pairs.</summary>
    /// <param name="extra">Additional lexers to register; later entries with the same key win.</param>
    /// <returns>A frozen registry.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="extra"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="extra"/> is empty.</exception>
    public static LexerRegistry CreateFromStringLexers(params (string LanguageId, Lexer Lexer)[] extra)
    {
        ArgumentNullException.ThrowIfNull(extra);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(extra.Length);
        return BuildCustom([], extra);
    }

    /// <summary>Builds a registry containing the built-ins plus <paramref name="extra"/>.</summary>
    /// <param name="extra">Additional lexers to register; later entries with the same key win.</param>
    /// <returns>A frozen registry.</returns>
    public static LexerRegistry Build(params LexerNameValue[] extra) =>
        extra.Length is 0 ? Default : BuildCustom(extra, []);

    /// <summary>Tries to resolve <paramref name="language"/> (case-insensitive ASCII) to a registered lexer.</summary>
    /// <param name="language">Language alias (UTF-8 bytes).</param>
    /// <param name="lexer">Resolved lexer on success.</param>
    /// <returns>True when registered.</returns>
    public bool TryGet(ReadOnlySpan<byte> language, out Lexer? lexer)
    {
        lexer = null;
        if (language.Length >= MaxAliasLength)
        {
            return false;
        }

        var index = GetBucketIndex(language);
        var bit = 1U << index;
        return ((_customMask & bit) != 0 && TryGetCustom(this, language, index, bit, out lexer))
            || TryGetBucket(BuiltIns[index], language, out lexer);
    }

    /// <summary>Searches candidate names without allocating a folded query.</summary>
    /// <param name="bucket">Candidate assignments.</param>
    /// <param name="language">Alias to resolve.</param>
    /// <param name="lexer">Assigned lexer.</param>
    /// <returns>Whether the bucket contains the name.</returns>
    private static bool TryGetBucket(LexerNameValue[] bucket, ReadOnlySpan<byte> language, out Lexer? lexer)
    {
        for (var i = 0; i < bucket.Length; i++)
        {
            if (!AsciiByteHelpers.EqualsIgnoreAsciiCase(language, bucket[i].LanguageId))
            {
                continue;
            }

            lexer = bucket[i].Lexer;
            return true;
        }

        lexer = null;
        return false;
    }

    /// <summary>Registers the CFamily language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterCFamilyAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.. "csharp"u8]] = CSharpLexer.Instance;
        map[[.."cs"u8]] = CSharpLexer.Instance;
        map[[.."c#"u8]] = CSharpLexer.Instance;
        map[[.."c"u8]] = CLexer.Instance;
        map[[.."h"u8]] = CLexer.Instance;
        map[[.."cpp"u8]] = CppLexer.Instance;
        map[[.."c++"u8]] = CppLexer.Instance;
        map[[.."cxx"u8]] = CppLexer.Instance;
        map[[.."cc"u8]] = CppLexer.Instance;
        map[[.."hpp"u8]] = CppLexer.Instance;
        map[[.."hxx"u8]] = CppLexer.Instance;
        map[[.."go"u8]] = GoLexer.Instance;
        map[[.."golang"u8]] = GoLexer.Instance;
        map[[.."rust"u8]] = RustLexer.Instance;
        map[[.."rs"u8]] = RustLexer.Instance;
        map[[.."java"u8]] = JavaLexer.Instance;
        map[[.."kotlin"u8]] = KotlinLexer.Instance;
        map[[.."kt"u8]] = KotlinLexer.Instance;
        map[[.."kts"u8]] = KotlinLexer.Instance;
        map[[.."swift"u8]] = SwiftLexer.Instance;
        map[[.."crystal"u8]] = CrystalLexer.Instance;
        map[[.."cr"u8]] = CrystalLexer.Instance;
        map[[.."v"u8]] = VLexer.Instance;
        map[[.."vlang"u8]] = VLexer.Instance;
        map[[.."scala"u8]] = ScalaLexer.Instance;
        map[[.."sc"u8]] = ScalaLexer.Instance;
        map[[.."groovy"u8]] = GroovyLexer.Instance;
        map[[.."gradle"u8]] = GroovyLexer.Instance;
        map[[.."dart"u8]] = DartLexer.Instance;
        map[[.."objc"u8]] = ObjectiveCLexer.Instance;
        map[[.."objective-c"u8]] = ObjectiveCLexer.Instance;
        map[[.."objectivec"u8]] = ObjectiveCLexer.Instance;
        map[[.."zig"u8]] = ZigLexer.Instance;
        map[[.."glsl"u8]] = GlslLexer.Instance;
        map[[.."vert"u8]] = GlslLexer.Instance;
        map[[.."frag"u8]] = GlslLexer.Instance;
        map[[.."geom"u8]] = GlslLexer.Instance;
        map[[.."tesc"u8]] = GlslLexer.Instance;
        map[[.."tese"u8]] = GlslLexer.Instance;
        map[[.."comp"u8]] = GlslLexer.Instance;
        map[[.."hlsl"u8]] = HlslLexer.Instance;
        map[[.."fx"u8]] = HlslLexer.Instance;
        map[[.."fxh"u8]] = HlslLexer.Instance;
    }

    /// <summary>Registers the Markup language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterMarkupAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."html"u8]] = HtmlLexer.Instance;
        map[[.."xml"u8]] = XmlLexer.Instance;
        map[[.."xhtml"u8]] = HtmlLexer.Instance;
        map[[.."svg"u8]] = XmlLexer.Instance;
        map[[.."razor"u8]] = RazorLexer.Instance;
        map[[.."cshtml"u8]] = RazorLexer.Instance;
        map[[.."markdown"u8]] = MarkdownLexer.Instance;
        map[[.."md"u8]] = MarkdownLexer.Instance;
        map[[.."mdx"u8]] = MarkdownLexer.Instance;
        map[[.."jinja"u8]] = JinjaLexer.Instance;
        map[[.."jinja2"u8]] = JinjaLexer.Instance;
        map[[.."twig"u8]] = JinjaLexer.Instance;
        map[[.."django"u8]] = JinjaLexer.Instance;
        map[[.."liquid"u8]] = LiquidLexer.Instance;
        map[[.."erb"u8]] = ErbLexer.Instance;
        map[[.."ejs"u8]] = ErbLexer.Instance;
        map[[.."handlebars"u8]] = HandlebarsLexer.Instance;
        map[[.."hbs"u8]] = HandlebarsLexer.Instance;
        map[[.."mustache"u8]] = HandlebarsLexer.Instance;
        map[[.."rst"u8]] = RstLexer.Instance;
        map[[.."rest"u8]] = RstLexer.Instance;
        map[[.."restructuredtext"u8]] = RstLexer.Instance;
    }

    /// <summary>Registers the Scripting language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterScriptingAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."typescript"u8]] = TypeScriptLexer.Instance;
        map[[.."ts"u8]] = TypeScriptLexer.Instance;
        map[[.."tsx"u8]] = TypeScriptLexer.Instance;
        map[[.."javascript"u8]] = JavaScriptLexer.Instance;
        map[[.."js"u8]] = JavaScriptLexer.Instance;
        map[[.."jsx"u8]] = JavaScriptLexer.Instance;
        map[[.."mjs"u8]] = JavaScriptLexer.Instance;
        map[[.."cjs"u8]] = JavaScriptLexer.Instance;
        map[[.."bash"u8]] = BashLexer.Instance;
        map[[.."sh"u8]] = BashLexer.Instance;
        map[[.."shell"u8]] = BashLexer.Instance;
        map[[.."zsh"u8]] = BashLexer.Instance;
        map[[.."python"u8]] = PythonLexer.Instance;
        map[[.."py"u8]] = PythonLexer.Instance;
        map[[.."ruby"u8]] = RubyLexer.Instance;
        map[[.."rb"u8]] = RubyLexer.Instance;
        map[[.."php"u8]] = PhpLexer.Instance;
        map[[.."phtml"u8]] = PhpLexer.Instance;
        map[[.."lua"u8]] = LuaLexer.Instance;
        map[[.."vbnet"u8]] = VbNetLexer.Instance;
        map[[.."vb"u8]] = VbNetLexer.Instance;
        map[[.."vb.net"u8]] = VbNetLexer.Instance;
        map[[.."r"u8]] = RLexer.Instance;
        map[[.."rscript"u8]] = RLexer.Instance;
        map[[.."splus"u8]] = RLexer.Instance;
        map[[.."julia"u8]] = JuliaLexer.Instance;
        map[[.."jl"u8]] = JuliaLexer.Instance;
        map[[.."matlab"u8]] = MatlabLexer.Instance;
        map[[.."octave"u8]] = MatlabLexer.Instance;
        map[[.."nim"u8]] = NimLexer.Instance;
        map[[.."nimrod"u8]] = NimLexer.Instance;
        map[[.."erlang"u8]] = ErlangLexer.Instance;
        map[[.."erl"u8]] = ErlangLexer.Instance;
        map[[.."elixir"u8]] = ElixirLexer.Instance;
        map[[.."ex"u8]] = ElixirLexer.Instance;
        map[[.."exs"u8]] = ElixirLexer.Instance;
        map[[.."ksh"u8]] = BashLexer.Instance;
        map[[.."fish"u8]] = BashLexer.Instance;
        map[[.."tcsh"u8]] = BashLexer.Instance;
        map[[.."csh"u8]] = BashLexer.Instance;
        map[[.."powershell"u8]] = PowerShellLexer.Instance;
        map[[.."ps1"u8]] = PowerShellLexer.Instance;
        map[[.."psm1"u8]] = PowerShellLexer.Instance;
        map[[.."pwsh"u8]] = PowerShellLexer.Instance;
        map[[.."posh"u8]] = PowerShellLexer.Instance;
        map[[.."perl"u8]] = PerlLexer.Instance;
        map[[.."pl"u8]] = PerlLexer.Instance;
        map[[.."pm"u8]] = PerlLexer.Instance;
        map[[.."perl5"u8]] = PerlLexer.Instance;
    }

    /// <summary>Registers the Data language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterDataAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."json"u8]] = JsonLexer.Instance;
        map[[.."yaml"u8]] = YamlLexer.Instance;
        map[[.."yml"u8]] = YamlLexer.Instance;
        map[[.."csv"u8]] = CsvLexer.Instance;
        map[[.."tsv"u8]] = CsvLexer.Instance;
        map[[.. "toml"u8]] = TomlLexer.Instance;
        map[[.."sql"u8]] = SqlLexer.Instance;
        map[[.."psql"u8]] = SqlLexer.Instance;
        map[[.."mysql"u8]] = SqlLexer.Instance;
        map[[.."tsql"u8]] = SqlLexer.Instance;
        map[[.."ini"u8]] = IniLexer.Instance;
        map[[.."cfg"u8]] = IniLexer.Instance;
        map[[.."conf"u8]] = IniLexer.Instance;
        map[[.."editorconfig"u8]] = IniLexer.Instance;
        map[[.."gitconfig"u8]] = IniLexer.Instance;
        map[[.."systemd"u8]] = IniLexer.Instance;
        map[[.."properties"u8]] = PropertiesLexer.Instance;
    }

    /// <summary>Registers the Misc language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterMiscAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."diff"u8]] = DiffLexer.Instance;
        map[[.."patch"u8]] = DiffLexer.Instance;
        map[[.."http"u8]] = HttpLexer.Instance;
        map[[.."text"u8]] = PassThroughLexer.Instance;
        map[[.."plain"u8]] = PassThroughLexer.Instance;
        map[[.."txt"u8]] = PassThroughLexer.Instance;
    }

    /// <summary>Registers the Functional language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterFunctionalAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."fsharp"u8]] = FSharpLexer.Instance;
        map[[.."fs"u8]] = FSharpLexer.Instance;
        map[[.."f#"u8]] = FSharpLexer.Instance;
        map[[.."elm"u8]] = ElmLexer.Instance;
        map[[.."commonlisp"u8]] = CommonLispLexer.Instance;
        map[[.."common-lisp"u8]] = CommonLispLexer.Instance;
        map[[.."cl"u8]] = CommonLispLexer.Instance;
        map[[.."ocaml"u8]] = OcamlLexer.Instance;
        map[[.."ml"u8]] = OcamlLexer.Instance;
        map[[.."haskell"u8]] = HaskellLexer.Instance;
        map[[.."hs"u8]] = HaskellLexer.Instance;
        map[[.."clojure"u8]] = ClojureLexer.Instance;
        map[[.."clj"u8]] = ClojureLexer.Instance;
        map[[.."cljs"u8]] = ClojureLexer.Instance;
        map[[.."cljc"u8]] = ClojureLexer.Instance;
        map[[.."edn"u8]] = ClojureLexer.Instance;
        map[[.."scheme"u8]] = SchemeLexer.Instance;
        map[[.."scm"u8]] = SchemeLexer.Instance;
        map[[.."racket"u8]] = SchemeLexer.Instance;
        map[[.."rkt"u8]] = SchemeLexer.Instance;
        map[[.."lisp"u8]] = SchemeLexer.Instance;
        map[[.."elisp"u8]] = SchemeLexer.Instance;
        map[[.."el"u8]] = SchemeLexer.Instance;
    }

    /// <summary>Registers the Schema language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterSchemaAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."graphql"u8]] = GraphQLLexer.Instance;
        map[[.."gql"u8]] = GraphQLLexer.Instance;
        map[[.."protobuf"u8]] = ProtobufLexer.Instance;
        map[[.."proto"u8]] = ProtobufLexer.Instance;
        map[[.."hcl"u8]] = HclLexer.Instance;
        map[[.."terraform"u8]] = HclLexer.Instance;
        map[[.."tf"u8]] = HclLexer.Instance;
    }

    /// <summary>Registers the Stylesheet language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterStylesheetAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."css"u8]] = CssLexer.Instance;
        map[[.."scss"u8]] = ScssLexer.Instance;
        map[[.."sass"u8]] = ScssLexer.Instance;
        map[[.."less"u8]] = LessLexer.Instance;
    }

    /// <summary>Registers the Build language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterBuildAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."dockerfile"u8]] = DockerfileLexer.Instance;
        map[[.."docker"u8]] = DockerfileLexer.Instance;
        map[[.."makefile"u8]] = MakefileLexer.Instance;
        map[[.."make"u8]] = MakefileLexer.Instance;
        map[[.."mf"u8]] = MakefileLexer.Instance;
        map[[.."bsdmake"u8]] = MakefileLexer.Instance;
        map[[.."cmake"u8]] = CMakeLexer.Instance;
        map[[.."nix"u8]] = NixLexer.Instance;
    }

    /// <summary>Registers the Asm language aliases.</summary>
    /// <param name = "map">Destination alias map.</param>
    private static void RegisterAsmAliases(Dictionary<byte[], Lexer> map)
    {
        map[[.."asm"u8]] = X86AsmLexer.Instance;
        map[[.."nasm"u8]] = X86AsmLexer.Instance;
        map[[.."gas"u8]] = X86AsmLexer.Instance;
        map[[.."x86"u8]] = X86AsmLexer.Instance;
        map[[.."x86asm"u8]] = X86AsmLexer.Instance;
        map[[.."arm"u8]] = ArmAsmLexer.Instance;
        map[[.."armasm"u8]] = ArmAsmLexer.Instance;
        map[[.."aarch64"u8]] = ArmAsmLexer.Instance;
        map[[.."wat"u8]] = WatLexer.Instance;
        map[[.."wast"u8]] = WatLexer.Instance;
        map[[.."wasm"u8]] = WatLexer.Instance;
    }

    /// <summary>Builds the map of built-in language aliases.</summary>
    /// <returns>The built-in alias map.</returns>
    private static LexerNameValue[][] CreateBuiltIns()
    {
        Dictionary<byte[], Lexer> map = [with (ByteArrayComparer.Instance)];
        RegisterCFamilyAliases(map);
        RegisterMarkupAliases(map);
        RegisterScriptingAliases(map);
        RegisterDataAliases(map);
        RegisterMiscAliases(map);
        RegisterFunctionalAliases(map);
        RegisterSchemaAliases(map);
        RegisterStylesheetAliases(map);
        RegisterBuildAliases(map);
        RegisterAsmAliases(map);
        return BuildBuckets(map);
    }

    /// <summary>Registers either byte-shaped or string-shaped assignments without retaining caller storage.</summary>
    /// <param name="bytes">Pre-encoded assignments, empty when strings are supplied.</param>
    /// <param name="strings">String assignments, empty when bytes are supplied.</param>
    /// <returns>A private overlay on the built-in registry.</returns>
    private static LexerRegistry BuildCustom(ReadOnlySpan<LexerNameValue> bytes, ReadOnlySpan<(string Name, Lexer Lexer)> strings)
    {
        var count = bytes.Length + strings.Length;
        Dictionary<byte[], Lexer>? map = null;
        LexerNameValue first = default;
        LexerNameValue second = default;
        Span<byte> scratch = stackalloc byte[MaxAliasLength];
        uint mask = 0;
        for (var i = 0; i < count; i++)
        {
            var length = strings.IsEmpty ? CopyAlias(bytes[i].LanguageId, scratch) : EncodeAlias(strings[i].Name, scratch);
            var name = scratch[..length];
            var lexer = strings.IsEmpty ? bytes[i].Lexer : strings[i].Lexer;
            var index = GetBucketIndex(name);
            mask |= 1U << index;
            if (map is null)
            {
                if (Assign(ref first, index, name, lexer) || Assign(ref second, index, name, lexer))
                {
                    continue;
                }

                map = new(ByteArrayComparer.Instance) { [first.LanguageId] = first.Lexer, [second.LanguageId] = second.Lexer };
            }

            SetAssignment(map, index, name, lexer);
        }

        if (map is not null)
        {
            return new(mask, default, SortCustom(map));
        }

        if (second.LanguageId is null)
        {
            return new(mask, first, null);
        }

        return new(mask, default, GetBucketIndex(first.LanguageId) <= GetBucketIndex(second.LanguageId)
            ? [first, second]
            : [second, first]);
    }

    /// <summary>Reuses an existing key or copies new custom bytes on first insertion.</summary>
    /// <param name="map">Distinct assignments.</param>
    /// <param name="index">Candidate built-in bucket.</param>
    /// <param name="name">Folded alias.</param>
    /// <param name="lexer">Latest value.</param>
    private static void SetAssignment(Dictionary<byte[], Lexer> map, int index, ReadOnlySpan<byte> name, Lexer lexer)
    {
        var key = FindBuiltInKey(index, name);
        if (key is not null)
        {
            map[key] = lexer;
            return;
        }

        var lookup = map.GetAlternateLookup<ReadOnlySpan<byte>>();
        lookup[name] = lexer;
    }

    /// <summary>Updates a matching assignment or takes ownership of a previously empty slot.</summary>
    /// <param name="slot">Assignment to inspect.</param>
    /// <param name="index">Bucket index.</param>
    /// <param name="name">Folded alias.</param>
    /// <param name="lexer">Latest value.</param>
    /// <returns>Whether the assignment fit.</returns>
    private static bool Assign(ref LexerNameValue slot, int index, ReadOnlySpan<byte> name, Lexer lexer)
    {
        var key = slot.LanguageId;
        if (key is null)
        {
            key = FindBuiltInKey(index, name) ?? name.ToArray();
        }
        else if (!name.SequenceEqual(key))
        {
            return false;
        }

        slot = new(key, lexer);
        return true;
    }

    /// <summary>Finds the existing immutable key when an assignment overrides a built-in.</summary>
    /// <param name="index">Candidate bucket.</param>
    /// <param name="name">Folded key bytes.</param>
    /// <returns>The shared key or null for a new alias.</returns>
    private static byte[]? FindBuiltInKey(int index, ReadOnlySpan<byte> name)
    {
        foreach (var entry in BuiltIns[index])
        {
            if (name.SequenceEqual(entry.LanguageId))
            {
                return entry.LanguageId;
            }
        }

        return null;
    }

    /// <summary>Encodes a string into bounded scratch space.</summary>
    /// <param name="name">String alias.</param>
    /// <param name="scratch">Scratch buffer for the folded name.</param>
    /// <returns>The number of bytes written.</returns>
    private static int EncodeAlias(string name, Span<byte> scratch)
    {
        ArgumentNullException.ThrowIfNull(name, "s");
        if (!Encoding.UTF8.TryGetBytes(name, scratch, out var length) || length >= MaxAliasLength)
        {
            throw AliasTooLong(Encoding.UTF8.GetBytes(name));
        }

        return CopyAlias(scratch[..length], scratch);
    }

    /// <summary>Folds ASCII into scratch without interpreting other bytes.</summary>
    /// <param name="name">Raw alias bytes.</param>
    /// <param name="scratch">Destination for the folded name.</param>
    /// <returns>The alias length.</returns>
    private static int CopyAlias(ReadOnlySpan<byte> name, Span<byte> scratch)
    {
        if (name.Length >= MaxAliasLength)
        {
            throw AliasTooLong(name);
        }

        for (var i = 0; i < name.Length; i++)
        {
            scratch[i] = AsciiByteHelpers.ToAsciiLowerByte(name[i]);
        }

        return name.Length;
    }

    /// <summary>Indexes the common built-in table.</summary>
    /// <param name="map">Distinct assignments.</param>
    /// <returns>The built-in bucket table.</returns>
    private static LexerNameValue[][] BuildBuckets(Dictionary<byte[], Lexer> map)
    {
        Span<int> counts = stackalloc int[BucketCount];
        counts.Clear();
        foreach (var key in map.Keys)
        {
            counts[GetBucketIndex(key)]++;
        }

        var buckets = new LexerNameValue[BucketCount][];
        for (var i = 0; i < counts.Length; i++)
        {
            buckets[i] = counts[i] == 0 ? [] : new LexerNameValue[counts[i]];
        }

        counts.Clear();
        foreach (var (key, lexer) in map)
        {
            var index = GetBucketIndex(key);
            buckets[index][counts[index]] = new(key, lexer);
            counts[index]++;
        }

        return buckets;
    }

    /// <summary>Groups distinct custom assignments into one exactly sized array.</summary>
    /// <param name="map">Distinct assignments.</param>
    /// <returns>Assignments sorted by bucket.</returns>
    private static LexerNameValue[] SortCustom(Dictionary<byte[], Lexer> map)
    {
        Span<int> starts = stackalloc int[BucketCount + 1];
        starts.Clear();
        foreach (var key in map.Keys)
        {
            starts[GetBucketIndex(key) + 1]++;
        }

        for (var i = 1; i < starts.Length; i++)
        {
            starts[i] += starts[i - 1];
        }

        var entries = new LexerNameValue[map.Count];
        foreach (var (key, lexer) in map)
        {
            var index = GetBucketIndex(key);
            entries[starts[index]] = new(key, lexer);
            starts[index]++;
        }

        return entries;
    }

    /// <summary>Selects the same bucket for both ASCII cases without folding the entire query.</summary>
    /// <param name="name">UTF-8 alias.</param>
    /// <returns>Candidate bucket index.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetBucketIndex(ReadOnlySpan<byte> name) =>
        name.IsEmpty ? 0 : (name.Length + name[0]) & (BucketCount - 1);

    /// <summary>Identifies an oversized registration.</summary>
    /// <param name="name">Original alias bytes.</param>
    /// <returns>Exception citing the public argument.</returns>
    private static ArgumentOutOfRangeException AliasTooLong(ReadOnlySpan<byte> name) =>
        new("extra", StringCompose.ConcatInt(
            StringCompose.Concat("Lexer alias '", Encoding.UTF8.GetString(AsciiByteHelpers.ToLowerCaseInvariant(name)), "' exceeds the "),
            MaxAliasLength,
            "-byte cap."));

    /// <summary>Searches the custom bucket for an assignment.</summary>
    /// <param name="registry">Registry containing the custom assignments.</param>
    /// <param name="name">Alias to resolve.</param>
    /// <param name="index">Index of its bucket.</param>
    /// <param name="bit">The bucket's bit in the active mask.</param>
    /// <param name="lexer">Assigned lexer.</param>
    /// <returns>Whether there is an override.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetCustom(LexerRegistry registry, ReadOnlySpan<byte> name, int index, uint bit, out Lexer? lexer)
    {
        var entries = registry._custom;
        if (entries is null)
        {
            lexer = registry._single.Lexer;
            return AsciiByteHelpers.EqualsIgnoreAsciiCase(name, registry._single.LanguageId);
        }

        if (entries.Length == BitOperations.PopCount(registry._customMask))
        {
            ref readonly var entry = ref entries[BitOperations.PopCount(registry._customMask & (bit - 1))];
            lexer = entry.Lexer;
            return AsciiByteHelpers.EqualsIgnoreAsciiCase(name, entry.LanguageId);
        }

        return SearchCustomBucket(entries, name, index, out lexer);
    }

    /// <summary>Searches a sorted table when multiple custom names share a bucket.</summary>
    /// <param name="entries">Assignments sorted by bucket.</param>
    /// <param name="name">Queried name.</param>
    /// <param name="index">Queried bucket.</param>
    /// <param name="lexer">Assigned lexer.</param>
    /// <returns>Whether the bucket contains this name.</returns>
    private static bool SearchCustomBucket(LexerNameValue[] entries, ReadOnlySpan<byte> name, int index, out Lexer? lexer)
    {
        var start = 0;
        var end = entries.Length;
        while (start < end)
        {
            var middle = start + ((end - start) >> 1);
            if (GetBucketIndex(entries[middle].LanguageId) < index)
            {
                start = middle + 1;
            }
            else
            {
                end = middle;
            }
        }

        for (var i = start; i < entries.Length && GetBucketIndex(entries[i].LanguageId) == index; i++)
        {
            if (!AsciiByteHelpers.EqualsIgnoreAsciiCase(name, entries[i].LanguageId))
            {
                continue;
            }

            lexer = entries[i].Lexer;
            return true;
        }

        lexer = null;
        return false;
    }
}
