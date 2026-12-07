// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.ContentLoader.Logging;

/// <summary>Reports failed document fetches.</summary>
internal static partial class ContentFetchLogging
{
    /// <summary>Logs a fetch failure.</summary>
    /// <param name="logger">Target logger.</param>
    /// <param name="loader">Loader name.</param>
    /// <param name="url">The URL that failed.</param>
    /// <param name="reason">Failure reason.</param>
    [LoggerMessage(Level = LogLevel.Error, Message = "Content loader '{Loader}': fetch of {Url} failed — {Reason}")]
    internal static partial void LogFetchFailed(ILogger logger, string loader, string url, string reason);
}
