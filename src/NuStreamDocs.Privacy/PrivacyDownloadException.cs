// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using NuStreamDocs.Common;

namespace NuStreamDocs.Privacy;

/// <summary>Thrown when one or more external assets fail to download and <see cref="PrivacyOptions.FailOnError"/> is set.</summary>
[System.Diagnostics.DebuggerDisplay("PrivacyDownloadException: {FailedUrls}")]
public sealed class PrivacyDownloadException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PrivacyDownloadException"/> class.</summary>
    /// <param name="failedUrls">The URLs that failed to download.</param>
    public PrivacyDownloadException(string[] failedUrls)
        : base(BuildMessage(failedUrls)) =>
        FailedUrls = failedUrls;

    /// <summary>Initializes a new instance of the <see cref="PrivacyDownloadException"/> class with a custom message.</summary>
    /// <param name="message">Exception message.</param>
    public PrivacyDownloadException(string message)
        : base(message) =>
        FailedUrls = [];

    /// <summary>Initializes a new instance of the <see cref="PrivacyDownloadException"/> class with a custom message and inner exception.</summary>
    /// <param name="message">Exception message.</param>
    /// <param name="innerException">Inner exception.</param>
    public PrivacyDownloadException(string message, Exception innerException)
        : base(message, innerException) =>
        FailedUrls = [];

    /// <summary>Initializes a new instance of the <see cref="PrivacyDownloadException"/> class with no failures.</summary>
    public PrivacyDownloadException()
        : this([])
    {
    }

    /// <summary>Gets the URLs that failed to download.</summary>
    public string[] FailedUrls { get; }

    /// <summary>Builds a message from the count and first failed URL.</summary>
    /// <param name="failedUrls">URLs that failed.</param>
    /// <returns>The exception message.</returns>
    private static string BuildMessage(string[] failedUrls) =>
        failedUrls.Length switch
        {
            0 => "Privacy plugin: no failed downloads.",
            1 => StringCompose.Concat("Privacy plugin: 1 external asset failed to download: ", failedUrls[0]),
            _ => BuildMultipleFailureMessage(failedUrls.Length, failedUrls[0])
        };

    /// <summary>Formats the count and URL directly into the final message.</summary>
    /// <param name="count">Number of failures.</param>
    /// <param name="firstUrl">First failed URL.</param>
    /// <returns>The formatted message.</returns>
    private static string BuildMultipleFailureMessage(int count, string firstUrl)
    {
        const string Prefix = "Privacy plugin: ";
        const string Detail = " external assets failed to download (first: ";
        const int CountedPrefixCapacity = 32;
        Span<char> countedPrefix = stackalloc char[CountedPrefixCapacity];
        Prefix.AsSpan().CopyTo(countedPrefix);
        _ = count.TryFormat(countedPrefix[Prefix.Length..], out var digits, provider: CultureInfo.InvariantCulture);

        var formatted = countedPrefix[..(Prefix.Length + digits)];
        return firstUrl.Length == 0
            ? string.Concat(formatted, $"{Detail})")
            : string.Concat(formatted, Detail, firstUrl, ")");
    }
}
