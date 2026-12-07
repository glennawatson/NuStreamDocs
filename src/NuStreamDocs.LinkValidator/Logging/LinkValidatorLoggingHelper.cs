// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.LinkValidator.Logging;

/// <summary>Source-generated logging helpers for the link validator plugin.</summary>
internal static partial class LinkValidatorLoggingHelper
{
    /// <summary>Logs the corpus-discovery summary emitted between the start log and the validators.</summary>
    /// <param name="logger">Target logger.</param>
    /// <param name="pageCount">Pages discovered.</param>
    /// <param name="internalLinkCount">Internal links found.</param>
    /// <param name="externalLinkCount">External links found.</param>
    [LoggerMessage(Level = LogLevel.Information,
        Message =
            "Validation corpus: {PageCount} page(s), {InternalLinkCount} internal link(s), {ExternalLinkCount} external link(s)")]
    internal static partial void LogValidationCorpus(ILogger logger, int pageCount, int internalLinkCount,
        int externalLinkCount);

    /// <summary>Logs a broken link at error severity (strict mode on).</summary>
    /// <param name="logger">Target logger.</param>
    /// <param name="sourcePage">Page on which the broken link was found.</param>
    /// <param name="message">Diagnostic message.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "{SourcePage}: {Message}")]
    internal static partial void LogBrokenLinkError(ILogger logger, string sourcePage, string message);

    /// <summary>Logs a broken link at warning severity (strict mode off).</summary>
    /// <param name="logger">Target logger.</param>
    /// <param name="sourcePage">Page on which the broken link was found.</param>
    /// <param name="message">Diagnostic message.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "{SourcePage}: {Message}")]
    internal static partial void LogBrokenLinkWarning(ILogger logger, string sourcePage, string message);
}
