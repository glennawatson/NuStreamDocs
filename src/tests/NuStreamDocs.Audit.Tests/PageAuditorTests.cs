// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Coverage for <see cref="PageAuditor"/> and the individual lint modules.</summary>
public class PageAuditorTests
{
    /// <summary>Head markup that satisfies the document-structure lints.</summary>
    private const string GoodHead =
        "<head><title>t</title><meta name=\"viewport\" content=\"width=device-width\"></head>";

    /// <summary>A well-formed page raises no findings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CleanPageHasNoFindings()
    {
        const string Html = "<!DOCTYPE html><html lang=\"en\">"
                            + "<head><title>Hi</title><meta name=\"viewport\" content=\"x\"><script src=\"/app.js\" defer></script></head>"
                            + "<body><h1>Title</h1><h2>Sub</h2><img src=\"a.png\" alt=\"A\" width=\"10\" height=\"10\"><a href=\"/x\">link text</a></body></html>";
        await Assert.That(RulesFor(Html)).IsEmpty();
    }

    /// <summary>An image without alt or dimensions raises both image lints.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ImageWithoutAltOrDimensions()
    {
        var rules = RulesFor(Wrap("<img src=\"a.png\">"));
        await Assert.That(rules).Contains(AuditRule.ImageMissingAlt);
        await Assert.That(rules).Contains(AuditRule.ImageMissingDimensions);
    }

    /// <summary>HTML tags, attributes and refresh directives match regardless of ASCII case or quote style.</summary>
    /// <param name="body">HTML fragment under test.</param>
    /// <param name="expected">Expected findings in audit order.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("<IMG>", new[] { AuditRule.ImageMissingAlt, AuditRule.ImageMissingDimensions })]
    [Arguments("<INPUT><SeLeCt></SeLeCt><TEXTAREA></TEXTAREA>", new[] { AuditRule.UnlabeledFormControl, AuditRule.UnlabeledFormControl, AuditRule.UnlabeledFormControl })]
    [Arguments("<img><META CONTENT='0;url=next' HTTP-EQUIV = 'ReFrEsH'>", new AuditRule[0])]
    [Arguments("<img><meta http-equiv=REFRESH>", new AuditRule[0])]
    [Arguments("<a href='/x'><IMG ALT='' WIDTH='1' HEIGHT='1'></a><button><SVG></SVG></button>", new AuditRule[0])]
    [Arguments("<button><i ARIA-LABEL='Save'></i></button><INPUT ID='x'><LABEL FOR='x'>X</LABEL>", new AuditRule[0])]
    [Arguments("<ScRiPt>const ignored = '<IMG>';</SCRIPT><TEXTAREA title='Edit'></textarea><IMG>", new[] { AuditRule.ImageMissingAlt, AuditRule.ImageMissingDimensions })]
    public async Task MatchesHtmlNamesAndRedirectSyntax(string body, AuditRule[] expected) =>
        await Assert.That(RulesFor(Wrap(body)).SequenceEqual(expected)).IsTrue();

    /// <summary>A page without tags or beginning with a real refresh declaration has no findings.</summary>
    /// <param name="html">The whole page, without a document wrapper.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("Text and <!-- <img> -->")]
    [Arguments("<MeTa http-equiv='refresh'><IMG>")]
    public async Task TaglessPagesAndLeadingRedirectsHaveNoFindings(string html)
    {
        var findings = PageAuditor.Audit("redirect.html", Encoding.UTF8.GetBytes(html), AuditOptions.Default);
        await Assert.That(ReferenceEquals(findings, Array.Empty<AuditDiagnostic>())).IsTrue();
    }

    /// <summary>Returning and reusing temporary storage does not change an earlier page's findings.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task ManyFindingsStayInOrderAndBelongToTheOriginalPage()
    {
        const int Images = 100;
        const int FindingsPerImage = 2;
        var html = Encoding.UTF8.GetBytes(Wrap(string.Concat(Enumerable.Repeat("<img>", Images))));
        var first = PageAuditor.Audit("first.html", html, AuditOptions.Default);
        var second = PageAuditor.Audit("second.html", html, AuditOptions.Default);
        await Assert.That(first.Length).IsEqualTo(Images * FindingsPerImage);
        await Assert.That(second.Length).IsEqualTo(first.Length);
        await Assert.That(Array.TrueForAll(first, static finding => finding.Page.Value == "first.html")).IsTrue();
        await Assert.That(Array.TrueForAll(second, static finding => finding.Page.Value == "second.html")).IsTrue();
        for (var index = 0; index < first.Length; index += FindingsPerImage)
        {
            await Assert.That(first[index].Rule).IsEqualTo(AuditRule.ImageMissingAlt);
            await Assert.That(first[index + 1].Rule).IsEqualTo(AuditRule.ImageMissingDimensions);
        }
    }

    /// <summary>An explicit empty alt and an aspect-ratio style suppress the image lints.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DecorativeImageWithAspectRatioIsClean()
    {
        var rules = RulesFor(Wrap("<img src=\"a.png\" alt=\"\" style=\"aspect-ratio: 16/9\">"));
        await Assert.That(rules).DoesNotContain(AuditRule.ImageMissingAlt);
        await Assert.That(rules).DoesNotContain(AuditRule.ImageMissingDimensions);
    }

    /// <summary>A skipped heading level and a missing h1 are both flagged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeadingOutlineProblems()
    {
        await Assert.That(RulesFor(WrapBody("<h1>a</h1><h3>b</h3>"))).Contains(AuditRule.HeadingLevelSkipped);
        await Assert.That(RulesFor(WrapBody("<h2>a</h2><h3>b</h3>"))).Contains(AuditRule.HeadingMissingH1);
        await Assert.That(RulesFor(WrapBody("<h1>a</h1><h1>b</h1>"))).Contains(AuditRule.HeadingMultipleH1);
    }

    /// <summary>Missing document landmarks are flagged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingDocumentLandmarks()
    {
        var rules = RulesFor("<html><head><title>  </title></head><body><h1>h</h1></body></html>");
        await Assert.That(rules).Contains(AuditRule.HtmlMissingLang);
        await Assert.That(rules).Contains(AuditRule.DocumentMissingTitle);
        await Assert.That(rules).Contains(AuditRule.DocumentMissingViewport);
    }

    /// <summary>An icon-only link with no accessible name is flagged; an aria-labeled one is not.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyAndLabeledLinks()
    {
        await Assert.That(RulesFor(Wrap("<a href=\"/x\"><i class=\"icon-home\"></i></a>")))
            .Contains(AuditRule.EmptyLink);
        await Assert.That(RulesFor(Wrap("<a href=\"/x\" aria-label=\"Home\"><i class=\"icon-home\"></i></a>")))
            .DoesNotContain(AuditRule.EmptyLink);
    }

    /// <summary>An empty button is flagged; one with text is not.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyAndTextButtons()
    {
        await Assert.That(RulesFor(Wrap("<button><span class=\"x\"></span></button>"))).Contains(AuditRule.EmptyButton);
        await Assert.That(RulesFor(Wrap("<button>Go</button>"))).DoesNotContain(AuditRule.EmptyButton);
    }

    /// <summary>A positive tabindex is flagged; zero is not.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PositiveTabIndex()
    {
        await Assert.That(RulesFor(Wrap("<div tabindex=\"3\">x</div>"))).Contains(AuditRule.PositiveTabIndex);
        await Assert.That(RulesFor(Wrap("<div tabindex=\"0\">x</div>"))).DoesNotContain(AuditRule.PositiveTabIndex);
    }

    /// <summary>An unlabeled input is flagged; a wrapped, for-linked, or hidden one is not.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FormControlLabels()
    {
        await Assert.That(RulesFor(Wrap("<input type=\"text\" id=\"q\">"))).Contains(AuditRule.UnlabeledFormControl);
        await Assert.That(RulesFor(Wrap("<label for=\"q\">Query</label><input type=\"text\" id=\"q\">")))
            .DoesNotContain(AuditRule.UnlabeledFormControl);
        await Assert.That(RulesFor(Wrap("<label>Query <input type=\"text\"></label>")))
            .DoesNotContain(AuditRule.UnlabeledFormControl);
        await Assert.That(RulesFor(Wrap("<input type=\"hidden\" name=\"q\">")))
            .DoesNotContain(AuditRule.UnlabeledFormControl);
    }

    /// <summary>A render-blocking head script is flagged; async/defer/module are not.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RenderBlockingScript()
    {
        const string Blocking =
            "<html lang=\"en\"><head><title>t</title><meta name=\"viewport\" content=\"x\"><script src=\"/a.js\"></script></head><body><h1>h</h1></body></html>";
        await Assert.That(RulesFor(Blocking)).Contains(AuditRule.RenderBlockingScript);

        const string Module =
            "<html lang=\"en\"><head><title>t</title><meta name=\"viewport\" content=\"x\"><script src=\"/a.js\" type=\"module\"></script></head><body><h1>h</h1></body></html>";
        await Assert.That(RulesFor(Module)).DoesNotContain(AuditRule.RenderBlockingScript);

        await Assert.That(RulesFor(Wrap("<script src=\"/a.js\"></script>")))
            .DoesNotContain(AuditRule.RenderBlockingScript);
    }

    /// <summary>A meta-refresh redirect stub produces no findings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RedirectStubIsSkipped()
    {
        var rules = RulesFor(
            "<html><head><meta http-equiv=\"refresh\" content=\"0; url=/new/\"></head><body></body></html>");
        await Assert.That(rules).IsEmpty();
    }

    /// <summary>A disabled rule does not fire.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DisabledRuleIsSkipped()
    {
        var options = AuditOptions.Default.Disable(AuditRule.ImageMissingAlt);
        var diagnostics = PageAuditor.Audit(
            "page.html",
            Encoding.UTF8.GetBytes(Wrap("<img src=\"a.png\" width=\"1\" height=\"1\">")),
            options);
        await Assert.That(Array.Exists(diagnostics, static d => d.Rule is AuditRule.ImageMissingAlt)).IsFalse();
    }

    /// <summary>Allows an individual lint to run without enabling the others.</summary>
    /// <param name="rule">The only enabled lint.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(AuditRule.EmptyLink)]
    [Arguments(AuditRule.EmptyButton)]
    [Arguments(AuditRule.PositiveTabIndex)]
    [Arguments(AuditRule.UnlabeledFormControl)]
    [Arguments(AuditRule.ImageMissingAlt)]
    [Arguments(AuditRule.ImageMissingDimensions)]
    [Arguments(AuditRule.HeadingLevelSkipped)]
    [Arguments(AuditRule.RenderBlockingScript)]
    public async Task Audit_OnlyOneRuleEnabled_ReturnsOnlyThatFinding(AuditRule rule)
    {
        var options = AuditOptions.Default with { DisabledRules = Array.FindAll(Enum.GetValues<AuditRule>(), other => other != rule) };
        var diagnostics = PageAuditor.Audit(
            "all-findings.html",
            "<html><head><script src='/a.js'></script></head><body><h1>Title</h1><h3>Skip</h3><img><a href='/x'></a><button></button><input tabindex='3'></body></html>"u8,
            options);

        await Assert.That(diagnostics.Length).IsEqualTo(1);
        await Assert.That(diagnostics[0].Rule).IsEqualTo(rule);
    }

    /// <summary>Does not apply whole-document landmarks to fragments or treat out-of-range headings as real headings.</summary>
    /// <param name="html">Markup without document landmarks or recognized headings.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<p>Fragment</p>")]
    [Arguments("<h0>Zero</h0><h7>Seven</h7><hx>Custom</hx>")]
    public async Task Audit_WithoutLandmarksOrActualHeadings_ReturnsNoFindings(string html) =>
        await Assert.That(RulesFor(html)).IsEmpty();

    /// <summary>Does not mistake metadata unrelated to the viewport for a viewport declaration.</summary>
    /// <param name="meta">Metadata that does not declare a viewport.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<meta charset='utf-8'>")]
    [Arguments("<meta name='description' content='About us'>")]
    public async Task Audit_HeadWithOtherMetadata_ReportsMissingViewport(string meta) =>
        await Assert.That(RulesFor($"<head><title>About</title>{meta}</head>")).Contains(AuditRule.DocumentMissingViewport);

    /// <summary>Requires a name only on actual links and accepts both visible text and accessible names.</summary>
    /// <param name="html">An anchor tag or a button with no unsupported accessibility lint.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<a id='target'></a>")]
    [Arguments("<a href=/read>Read more")]
    [Arguments("<button title='Save'></button>")]
    [Arguments("<button aria-labelledby='external-name'></button>")]
    public async Task Audit_NamedControlOrAnchorOnly_ReturnsNoFindings(string html)
    {
        var rules = RulesFor(html);
        await Assert.That(rules).DoesNotContain(AuditRule.EmptyLink);
        await Assert.That(rules).DoesNotContain(AuditRule.EmptyButton);
    }

    /// <summary>Only lints a tabindex value when the entire attribute is a positive integer.</summary>
    /// <param name="value">The value assigned to tabindex.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("n/a")]
    [Arguments("1px")]
    [Arguments(" -1 ")]
    public async Task Audit_InvalidOrNonPositiveTabIndex_ReturnsNoFindings(string value) =>
        await Assert.That(RulesFor($"<div tabindex='{value}'></div>")).IsEmpty();

    /// <summary>Lints a form control without a name or a label and accepts explicitly named controls.</summary>
    /// <param name="html">The form markup to audit.</param>
    /// <param name="expected">Whether the form lint should fire.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<select id=' '></select>", true)]
    [Arguments("<textarea></textarea>", true)]
    [Arguments("<input aria-label='Search' />", false)]
    [Arguments("<label for=' '></label><input id='other'>", true)]
    public async Task Audit_FormControlWithoutOrWithName_ReportsExpectedFinding(string html, bool expected) =>
        await Assert.That(RulesFor(html).Contains(AuditRule.UnlabeledFormControl)).IsEqualTo(expected);

    /// <summary>Recognizes inline scripts and scheduling attributes without treating unrelated script types as deferred.</summary>
    /// <param name="script">The script markup in the head.</param>
    /// <param name="expected">Whether the blocking-script lint should fire.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<script>const answer = 42;</script>", false)]
    [Arguments("<script src='/app.js' async></script>", false)]
    [Arguments("<script src='/app.js' type='text/javascript'></script>", true)]
    public async Task Audit_HeadScript_ReportsOnlyBlockingExternalScripts(string script, bool expected) =>
        await Assert.That(RulesFor($"<head>{script}</head>").Contains(AuditRule.RenderBlockingScript)).IsEqualTo(expected);

    /// <summary>Wraps a body fragment in a clean document shell containing a single <c>&lt;h1&gt;</c>.</summary>
    /// <param name="bodyFragment">Markup to place after the heading.</param>
    /// <returns>A complete HTML document.</returns>
    private static string Wrap(string bodyFragment) =>
        $"<html lang=\"en\">{GoodHead}<body><h1>h</h1>{bodyFragment}</body></html>";

    /// <summary>Wraps body markup (including its own headings) in a clean document shell.</summary>
    /// <param name="body">Body markup.</param>
    /// <returns>A complete HTML document.</returns>
    private static string WrapBody(string body) =>
        $"<html lang=\"en\">{GoodHead}<body>{body}</body></html>";

    /// <summary>Audits a page and returns the rules that fired.</summary>
    /// <param name="html">Page HTML.</param>
    /// <returns>The set of fired rules.</returns>
    private static AuditRule[] RulesFor(string html)
    {
        var diagnostics = PageAuditor.Audit("page.html", Encoding.UTF8.GetBytes(html), AuditOptions.Default);
        var rules = new AuditRule[diagnostics.Length];
        for (var i = 0; i < diagnostics.Length; i++)
        {
            rules[i] = diagnostics[i].Rule;
        }

        return rules;
    }
}
