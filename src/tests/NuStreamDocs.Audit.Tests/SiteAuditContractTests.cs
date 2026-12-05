// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Checks the findings published for a complete site.</summary>
public class SiteAuditContractTests
{
    /// <summary>Strictness controls the result, not which pages are reported or their order.</summary>
    /// <param name="cancellationToken">Cancels the fixture writes and audit.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [NotInParallel]
    public async Task GeneratedSiteFindingsRemainOrderedInEitherMode(CancellationToken cancellationToken)
    {
        const int Samples = 40;
        const int MaximumPages = 8;
        const int FailureExitCode = 2;
        const int FolderCount = 2;
        var previous = Environment.ExitCode;
        try
        {
            await Gen.Select(Gen.Bool.Array[1, MaximumPages], Gen.Bool).SampleAsync(
                async (missingAlt, strict) =>
                {
                    var root = Directory.CreateTempSubdirectory();
                    try
                    {
                        var nested = root.CreateSubdirectory("guide");
                        List<string> expected = [];
                        for (var i = missingAlt.Length - 1; i >= 0; i--)
                        {
                            var filename = $"page-{i}.html";
                            var folder = i % FolderCount == 0 ? nested : root;
                            var markup = missingAlt[i] ? "<img width='1' height='1'>" : "<img alt='' width='1' height='1'>";
                            await File.WriteAllTextAsync(Path.Combine(folder.FullName, filename), markup, cancellationToken);
                            if (missingAlt[i])
                            {
                                expected.Add(folder == nested ? $"guide/{filename}" : filename);
                            }
                        }

                        expected.Sort(StringComparer.Ordinal);
                        Environment.ExitCode = 0;
                        var audit = new AuditPlugin(AuditOptions.Default with { Strict = strict });
                        await audit.FinalizeAsync(new(root.FullName, []), cancellationToken);
                        await Assert.That(Environment.ExitCode).IsEqualTo(strict && expected.Count != 0 ? FailureExitCode : 0);
                        await Assert.That(audit.LastDiagnostics.Length).IsEqualTo(expected.Count);
                        for (var i = 0; i < expected.Count; i++)
                        {
                            await Assert.That(audit.LastDiagnostics[i].Page.Value).IsEqualTo(expected[i]);
                            await Assert.That(audit.LastDiagnostics[i].Rule).IsEqualTo(AuditRule.ImageMissingAlt);
                        }
                    }
                    finally
                    {
                        root.Delete(true);
                    }
                },
                iter: Samples,
                threads: 1);
        }
        finally
        {
            Environment.ExitCode = previous;
        }
    }
}
