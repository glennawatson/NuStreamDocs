// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Reflection;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Templating;
using NuStreamDocs.Theme.Common;

namespace NuStreamDocs.Theme.Material.Tests;

/// <summary>Checks shared asset, URL, and shortcode behavior with generated inputs.</summary>
public class ThemeCommonModelTests
{
    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 200;

    /// <summary>Maximum generated token size.</summary>
    private const int NameLimit = 24;

    /// <summary>Option name used in validation properties.</summary>
    private const string SiteUrl = "SiteUrl";

    /// <summary>MSBuild substitutions apply only to directory parts, not to the final filename or namespace.</summary>
    [Test]
    public void ResourceName_MatchesSegmentTranslation()
    {
        var segment = Gen.String[Gen.Char['-', 'λ'], 1, NameLimit];
        Gen.Select(segment, segment, segment).Sample(
            static sample =>
            {
                var (prefix, directory, file) = sample;
                var finalSegment = file[(file.LastIndexOf('/') + 1)..];
                var relative = $"{directory}/{file}";
                var parent = relative[..relative.LastIndexOf('/')];
                var translated = parent.Replace('/', '.').Replace('@', '_').Replace('-', '_');
                var expected = $"{prefix}.Templates.{translated}.{finalSegment}";
                return EmbeddedAssetLoader.ToResourceName($"{prefix}.", relative).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected));
            },
            iter: Samples);
    }

    /// <summary>The asset registry snapshots each distinct source path with its original bytes.</summary>
    [Test]
    public void LoadStaticAssets_RetainsPathsAndData()
    {
        const int pathLimit = 12;
        Gen.String[Gen.Char['α', 'ω'], 1, NameLimit].Array[0, pathLimit].Sample(
            static names =>
            {
                var paths = Array.ConvertAll(names, static name => new FilePath($"assets/{name}.svg"));
                var map = ThemeModelLoader.LoadStaticAssets(paths, static (in FilePath path) => Encoding.UTF8.GetBytes(path.Value));
                var entries = ThemeModelLoader.BuildStaticAssetEntries(map);
                HashSet<FilePath> expected = [.. paths];
                for (var i = 0; i < entries.Length; i++)
                {
                    var (key, bytes) = entries[i];
                    if (!expected.Remove(key) || !bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(key.Value)))
                    {
                        return false;
                    }
                }

                return expected.Count is 0;
            },
            iter: Samples);
    }

    /// <summary>A loaded page resolves standard partials to their independently supplied contents.</summary>
    [Test]
    public void LoadPage_ExpandsTheProvidedStandardPartials()
    {
        var text = Gen.String[Gen.Char['α', 'ω'], 1, NameLimit];
        Gen.Select(text, text).Sample(
            static sample =>
            {
                var (header, footer) = sample;
                var partials = ThemeModelLoader.LoadStandardPartials((in FilePath path) =>
                    Encoding.UTF8.GetBytes(path.FileNameWithoutExtension == "header" ? header : footer));
                var template = ThemeModelLoader.LoadPage(static (in FilePath path) => [.. "{{>header}}|{{>footer}}"u8]);
                ArrayBufferWriter<byte> output = new();
                template.Render(TemplateData.Empty, partials, output);
                return output.WrittenSpan.SequenceEqual(Encoding.UTF8.GetBytes($"{header}|{footer}"));
            },
            iter: Samples);
    }

    /// <summary>Valid HTTP paths pass inspection, while a fragment or query gets a diagnostic.</summary>
    [Test]
    public void Inspect_RejectsFragmentsAndQueries()
    {
        var name = Gen.String[Gen.Char.AlphaNumeric, 1, NameLimit];
        Gen.Select(name, Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            static sample =>
            {
                var (path, secure, addSuffix, useFragment) = sample;
                var scheme = secure ? "https" : "http";
                var suffix = (addSuffix, useFragment) switch
                {
                    (true, true) => "#heading",
                    (true, false) => "?q=value",
                    _ => string.Empty,
                };
                var bytes = Encoding.UTF8.GetBytes($"{scheme}://example.test/{path}{suffix}");
                var result = ThemeUrlValidator.Inspect(SiteUrl, bytes, true);
                return result.IsEmpty != addSuffix;
            },
            iter: Samples);
    }

    /// <summary>A required but missing site URL is diagnosable without attempting to render pages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Inspect_MissingRequiredUrl_ReportsDiagnostic()
    {
        var required = ThemeUrlValidator.Inspect(SiteUrl, [], true);

        await Assert.That(required.Value).Contains("is required");
        await Assert.That(ThemeUrlValidator.Inspect(SiteUrl, [], false).IsEmpty).IsTrue();
    }

    /// <summary>Font ligatures replace dashes, but inline and fenced code keep authored bytes.</summary>
    [Test]
    public void Rewrite_LeavesCodeAndTransformsOnlyProse()
    {
        var word = Gen.String[Gen.Char['a', 'z'], 1, NameLimit];
        Gen.Select(word, word, Gen.Bool).Sample(
            static sample =>
            {
                var (left, right, fence) = sample;
                var icon = $":material-{left}-{right}:";
                var code = fence ? $"~~~\n{icon}\n~~~\n" : $"\u0060{icon}\u0060\n";
                var prose = $"{code}{icon}";
                var expected = $"{code}<span class=\"icons\">{left}_{right}</span>";
                ArrayBufferWriter<byte> output = new();
                IconShortcodeRewriter.Rewrite(Encoding.UTF8.GetBytes(prose), output, "icons"u8);
                return output.WrittenSpan.SequenceEqual(Encoding.UTF8.GetBytes(expected));
            },
            iter: Samples);
    }

    /// <summary>SVG resolution takes precedence over ligatures; incomplete FontAwesome styles remain literal.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Rewrite_ResolvesSvgAndRejectsIncompleteStyles()
    {
        ArrayBufferWriter<byte> output = new();
        IconShortcodeRewriter.Rewrite(":material-sample: :material-missing: :fontawesome-solid: :fontawesome--user: :fontawesome-solid-:"u8, output, "icons"u8, new InlineIcon());

        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo("<svg/> <span class=\"icons\">missing</span> :fontawesome-solid: :fontawesome--user: :fontawesome-solid-:");
    }

    /// <summary>The generator tag works for builds with no version metadata or a plain version.</summary>
    /// <param name="version">Informational version, or null to omit the attribute.</param>
    /// <param name="expected">The generator tag without a metadata suffix.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(null, "nustreamdocs-")]
    [Arguments("2.0.0", "nustreamdocs-2.0.0")]
    [Arguments("2.0.0+local", "nustreamdocs-2.0.0")]
    public async Task BuildGeneratorBytes_UsesInformationalVersionWithoutMetadata(string? version, string expected) =>
        await Assert.That(Encoding.UTF8.GetString(ThemeShellBytes.BuildGeneratorBytes(new VersionAssembly(version)))).IsEqualTo(expected);

    /// <summary>Writes predictable inline markup for the sample icon.</summary>
    private sealed class InlineIcon : IIconResolver
    {
        /// <inheritdoc/>
        public bool TryResolve(ReadOnlySpan<byte> iconName, IBufferWriter<byte> writer)
        {
            if (!iconName.SequenceEqual("sample"u8))
            {
                return false;
            }

            writer.Write("<svg/>"u8);
            return true;
        }
    }

    /// <summary>Supplies only the informational version for the generator metadata.</summary>
    /// <param name="version">Informational version, or null when not present.</param>
    private sealed class VersionAssembly(string? version) : Assembly
    {
        /// <inheritdoc/>
        public override Attribute[] GetCustomAttributes(Type attributeType, bool inherit) =>
            version is null ? [] : [new AssemblyInformationalVersionAttribute(version)];
    }
}
