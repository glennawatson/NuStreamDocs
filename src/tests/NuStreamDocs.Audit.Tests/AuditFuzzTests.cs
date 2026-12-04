// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Checks the findings raised by generated offline pages and the selected rule options.</summary>
public class AuditFuzzTests
{
    /// <summary>Maximum length of a generated page identifier.</summary>
    private const int NameLength = 20;

    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 128;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Document head that supplies a title and a viewport.</summary>
    private const string RequiredMetadata = "<title>Example</title><meta name=\"viewport\" content=\"width=device-width\">";

    /// <summary>Refresh metadata discriminant that may also appear literally in rendered documentation.</summary>
    private const string Refresh = "http-equiv=\"refresh\"";

    /// <summary>Independent image, form, heading, and script mistakes are reported unless their own rule is disabled.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RuleTogglesFilterOnlyMatchingFindings() =>
        Gen.Select(
                Gen.String[Gen.Char.AlphaNumeric, 1, NameLength],
                Gen.Bool,
                Gen.Bool,
                Gen.Bool,
                Gen.Bool,
                Gen.OneOf(Enum.GetValues<AuditRule>()))
            .Sample(
                static sample =>
                {
                    var (name, alt, dimensions, label, defer, disabled) = sample;
                    var script = $"<script src=\"/scripts/{name}.js\"{(defer ? " defer" : string.Empty)}></script>";
                    var image = $"<img src=\"/{name}.svg\"{(alt ? " alt=\"\"" : string.Empty)}{(dimensions ? " width=\"8\" height=\"8\"" : string.Empty)}>";
                    var control = $"<input id=\"{name}\"{(label ? " aria-label=\"Example\"" : string.Empty)}>";
                    var html = $"<html lang=\"en\"><head>{RequiredMetadata}{script}</head><body><h1>Page</h1><h3>{name}</h3>{image}{control}</body></html>";
                    UrlPath page = $"/guide/{name}/";
                    var options = AuditOptions.Default with { DisabledRules = [disabled] };
                    var findings = PageAuditor.Audit(page, Encoding.UTF8.GetBytes(html), options);
                    List<AuditRule> expected = [];
                    AddExpected(expected, AuditRule.ImageMissingAlt, !alt, disabled);
                    AddExpected(expected, AuditRule.ImageMissingDimensions, !dimensions, disabled);
                    AddExpected(expected, AuditRule.HeadingLevelSkipped, true, disabled);
                    AddExpected(expected, AuditRule.UnlabeledFormControl, !label, disabled);
                    AddExpected(expected, AuditRule.RenderBlockingScript, !defer, disabled);
                    return Matches(findings, page, expected);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Redirect stubs are skipped, while ordinary pages that mention refresh markup are still audited.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RefreshTextIsNotRedirectMetadata() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.OneOf("meta", "text", "comment", "attribute"))
            .Sample(
                static sample =>
                {
                    var (name, shape) = sample;
                    var metadata = shape switch
                    {
                        "meta" => $"<meta {Refresh} content=\"0; url=/{name}/\">",
                        "attribute" => $"<meta http-equiv=\"content-type\" data-example='{Refresh}'>",
                        _ => string.Empty,
                    };
                    var note = shape switch
                    {
                        "text" => $"<p>Example: <code>{Refresh}</code></p>",
                        "comment" => $"<!-- Example: <meta {Refresh}> -->",
                        _ => string.Empty,
                    };
                    var html = $"<html lang=\"en\"><head>{RequiredMetadata}{metadata}</head><body><h1>{name}</h1>{note}<img src=\"/{name}.svg\" width=\"8\" height=\"8\"></body></html>";
                    var result = PageAuditor.Audit($"/{name}/", Encoding.UTF8.GetBytes(html), AuditOptions.Default);
                    return shape == "meta"
                        ? result is []
                        : result is [{ Rule: AuditRule.ImageMissingAlt }];
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Adds a known finding unless the generated model disables its rule.</summary>
    /// <param name="expected">Expected findings in reporting order.</param>
    /// <param name="rule">The rule that detected the condition.</param>
    /// <param name="detected">Whether the generated markup has the condition.</param>
    /// <param name="disabled">The disabled rule, if it matches this finding.</param>
    private static void AddExpected(List<AuditRule> expected, AuditRule rule, bool detected, AuditRule disabled)
    {
        if (detected && rule != disabled)
        {
            expected.Add(rule);
        }
    }

    /// <summary>Compares every emitted finding's rule and page to the generated model.</summary>
    /// <param name="actual">The page findings.</param>
    /// <param name="page">The generated site URL.</param>
    /// <param name="expected">Expected rules in reporting order.</param>
    /// <returns>True when each finding has the expected rule, route and a message.</returns>
    private static bool Matches(AuditDiagnostic[] actual, UrlPath page, List<AuditRule> expected)
    {
        if (actual.Length != expected.Count)
        {
            return false;
        }

        for (var i = 0; i < actual.Length; i++)
        {
            if (actual[i].Rule != expected[i] || actual[i].Page != page || string.IsNullOrEmpty(actual[i].Message))
            {
                return false;
            }
        }

        return true;
    }
}
