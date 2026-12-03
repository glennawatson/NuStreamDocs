// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Feedback;

/// <summary>Configuration for <see cref="FeedbackPlugin"/>.</summary>
/// <param name="Title">UTF-8 question shown above the buttons.</param>
/// <param name="HelpfulLabel">UTF-8 label of the button that records a positive answer.</param>
/// <param name="NotHelpfulLabel">UTF-8 label of the button that records a negative answer.</param>
/// <param name="ThankYouText">UTF-8 text shown after either answer.</param>
/// <param name="NotHelpfulLinkTemplate">
/// UTF-8 URL template for a link shown after a negative answer; empty shows no link. The placeholders
/// <c>{title}</c> and <c>{url}</c> are replaced in the browser with the URL-encoded page title and page address.
/// </param>
/// <param name="NotHelpfulLinkText">UTF-8 text of the link built from <paramref name="NotHelpfulLinkTemplate"/>.</param>
[System.Diagnostics.DebuggerDisplay("FeedbackOptions: {ToString(),nq}")]
public sealed record FeedbackOptions(
    byte[] Title,
    byte[] HelpfulLabel,
    byte[] NotHelpfulLabel,
    byte[] ThankYouText,
    byte[] NotHelpfulLinkTemplate,
    byte[] NotHelpfulLinkText)
{
    /// <summary>Gets the default options with English text and no link after a negative answer.</summary>
    public static FeedbackOptions Default => new(
        [.. "Was this page helpful?"u8],
        [.. "Yes"u8],
        [.. "No"u8],
        [.. "Thanks for your feedback!"u8],
        [],
        [.. "Tell us how to improve this page"u8]);
}
