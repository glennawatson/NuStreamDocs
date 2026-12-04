// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;

namespace NuStreamDocs.ParityCheck.Tests;

/// <summary>Offline models for the normalization and reference-selection rules.</summary>
public sealed class ParityModelTests
{
    /// <summary>Checks the renderer and the HTML comparison against the same authored plain-text heading.</summary>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task Normalize_GeneratedEquivalentMarkup_MatchesThePlainHeading()
    {
        const int Samples = 80;
        var words = Gen.String[Gen.Char['a', 'z'], 1, 16];
        await Gen.Select(words, Gen.Bool, Gen.Bool).SampleAsync(
            static async (word, reverseAttributes, windowsLines) =>
            {
                var newline = windowsLines ? "\r\n" : "\n";
                var entity = windowsLines ? "caf&#xE9;" : "caf&#233;";
                var attributes = reverseAttributes ? "style='color: black' ID='old' class='theme'" : "class=theme id=new STYLE='color: black'";
                var decorated = $"{newline}  <H2 {attributes}> {word}\t {entity} &amp; tea </H2>{newline}";
                var canonical = $"<h2>{word} café &amp; tea</h2>";
                var rendered = OursRenderer.Render($"## {word} café &amp; tea{newline}");

                await Assert.That(HtmlNormalizer.Normalize(decorated)).IsEqualTo(canonical);
                await Assert.That(rendered.Html).IsNotNull();
                await Assert.That(HtmlNormalizer.Normalize(rendered.Html!)).IsEqualTo(canonical);
                await Assert.That(HtmlNormalizer.Normalize($"<pre>{word}  {entity}</pre>")).IsEqualTo($"<pre>{word}  café</pre>");
            },
            iter: Samples);
    }

    /// <summary>Reference priority, pins, and missing results produce the documented distinct statuses.</summary>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task Evaluate_GeneratedEngineResults_FollowTheDecisionTable()
    {
        const int Samples = 48;
        var words = Gen.String[Gen.Char['a', 'z'], 1, 16];
        await words.SampleAsync(
            static async word =>
            {
                const string Id = "generated/heading";
                const string Reason = "Documented difference";
                const string PrimaryName = "Zensical";
                var primary = $"<p>{word} primary</p>";
                var secondary = $"<p>{word} secondary</p>";
                var other = $"<p>{word} ordinary</p>";
                var mkdocs = Engine("MkDocs", Id, secondary);
                var zensical = Engine(PrimaryName, Id, primary);
                var missing = Engine(PrimaryName, Id, null);
                var unavailable = ReferenceEngine.Disabled(PrimaryName, "not installed");
                var fragment = new Fragment(Id, "generated", word, null);

                await CheckAsync(ParityStatus.Pass, fragment, primary, mkdocs, zensical);
                await CheckAsync(ParityStatus.MkDocsOnly, fragment, secondary, mkdocs, zensical);
                await CheckAsync(ParityStatus.Diff, fragment, other, mkdocs, zensical);
                await CheckAsync(ParityStatus.NoReference, fragment, secondary, mkdocs, missing);
                await CheckAsync(ParityStatus.Pass, fragment, secondary, mkdocs, unavailable);
                await CheckAsync(ParityStatus.Error, fragment, null, mkdocs, zensical);

                var deviation = fragment with { Expect = new(ExpectationKinds.Deviation, Reason, other) };
                await CheckAsync(ParityStatus.Expected, deviation, other, mkdocs, zensical);
                await CheckAsync(ParityStatus.StaleExpect, deviation, primary, mkdocs, zensical);
                await CheckAsync(ParityStatus.Changed, deviation, secondary, mkdocs, zensical);
                var extension = fragment with { Expect = new(ExpectationKinds.Extension, Reason, null) };
                await CheckAsync(ParityStatus.Extension, extension, secondary, mkdocs, zensical);
                await CheckAsync(ParityStatus.Extension, extension, secondary, mkdocs, unavailable);
                await CheckAsync(ParityStatus.Diff, extension, other, mkdocs, zensical);
                var knownBug = fragment with { Expect = new(ExpectationKinds.KnownBug, Reason, other) };
                await CheckAsync(ParityStatus.KnownBug, knownBug, other, mkdocs, zensical);
            },
            iter: Samples);
    }

    /// <summary>Creates a local engine result without launching a reference process.</summary>
    /// <param name="name">Reference name.</param>
    /// <param name="id">Fragment identifier.</param>
    /// <param name="html">Rendered output, or null to model an engine error.</param>
    /// <returns>The reference result.</returns>
    private static ReferenceEngine Engine(string name, string id, string? html) =>
        new(name, name, null, new(StringComparer.Ordinal) { [id] = new(html, null) });

    /// <summary>Asserts one decision-table row against synthetic engine output.</summary>
    /// <param name="expected">Expected classification from the documented policy.</param>
    /// <param name="fragment">Authored fragment and optional pin.</param>
    /// <param name="html">Our output, or null to represent a renderer failure.</param>
    /// <param name="mkdocs">MkDocs fixture output.</param>
    /// <param name="zensical">Zensical fixture output.</param>
    /// <returns>The asynchronous assertion.</returns>
    private static async Task CheckAsync(ParityStatus expected, Fragment fragment, string? html, ReferenceEngine mkdocs, ReferenceEngine zensical)
    {
        var ours = new RenderResult(html, html is null ? "renderer failure" : null);
        var outcome = ParityClassifier.Evaluate(fragment, ours, mkdocs, zensical);
        await Assert.That(outcome.Status).IsEqualTo(expected);
    }
}
