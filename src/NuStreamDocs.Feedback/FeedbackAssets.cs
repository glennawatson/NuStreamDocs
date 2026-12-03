// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Feedback;

/// <summary>Stylesheet and script shipped with the feedback widget. The stylesheet uses the Material 3 color tokens with plain fallbacks.</summary>
internal static class FeedbackAssets
{
    /// <summary>Gets the stylesheet.</summary>
    public static ReadOnlySpan<byte> Css =>
        """
        .nd-feedback{margin:2.5em 0 1em;padding-top:1rem;border-top:1px solid var(--md-sys-color-outline-variant,rgba(0,0,0,.12));font-size:.9em}
        .nd-feedback__title{margin:0 0 .5rem;font-weight:600}
        .nd-feedback__buttons{display:flex;flex-wrap:wrap;gap:.5rem}
        .nd-feedback__button{cursor:pointer;padding:.35rem 1.1rem;border-radius:999px;font:inherit;background:transparent;
        color:var(--md-sys-color-primary,inherit);border:1px solid var(--md-sys-color-outline,currentColor)}
        .nd-feedback__button:hover:not(:disabled){background:var(--md-sys-color-secondary-container,rgba(0,0,0,.06))}
        .nd-feedback__button:focus-visible{outline:2px solid var(--md-sys-color-primary,currentColor);outline-offset:2px}
        .nd-feedback__button:disabled{cursor:default;opacity:.6}
        .nd-feedback__button[aria-pressed="true"]{opacity:1;background:var(--md-sys-color-secondary-container,rgba(0,0,0,.06));
        color:var(--md-sys-color-on-secondary-container,inherit)}
        .nd-feedback__note{margin:.75rem 0 0}
        .nd-feedback__note[hidden]{display:none}
        """u8;

    /// <summary>Gets the script that records an answer and shows the thank-you text.</summary>
    public static ReadOnlySpan<byte> Script =>
        """
        (function () {
          "use strict";
          var BOUND = "ndFeedbackBound";

          function report(helpful) {
            var page = window.location.pathname;
            var answer = helpful ? "yes" : "no";
            try {
              if (typeof window.gtag === "function") {
                window.gtag("event", "feedback", { event_category: "feedback", page: page, data: helpful ? "1" : "0" });
              }
              if (typeof window.plausible === "function") {
                window.plausible("Feedback", { props: { page: page, helpful: answer } });
              }
              if (window.umami && typeof window.umami.track === "function") {
                window.umami.track("feedback", { page: page, helpful: answer });
              }
              if (window.fathom && typeof window.fathom.trackEvent === "function") {
                window.fathom.trackEvent(helpful ? "feedback: helpful" : "feedback: not helpful");
              }
            } catch (ignored) {
              /* analytics must never break the page */
            }
          }

          function buildLink(template, text) {
            var href = template
              .split("{title}").join(encodeURIComponent(document.title))
              .split("{url}").join(encodeURIComponent(window.location.href));
            if (!/^(https?:\/\/|\/)/i.test(href)) {
              return null;
            }
            var link = document.createElement("a");
            link.href = href;
            link.rel = "noopener";
            link.textContent = text;
            return link;
          }

          function answer(root, helpful, pressed) {
            var buttons = root.querySelectorAll("[data-nd-feedback-value]");
            for (var i = 0; i < buttons.length; i++) {
              buttons[i].disabled = true;
              buttons[i].setAttribute("aria-pressed", buttons[i] === pressed ? "true" : "false");
            }
            report(helpful);
            var note = root.querySelector(".nd-feedback__note");
            if (!note) {
              return;
            }
            note.textContent = root.getAttribute("data-thanks") || "";
            var template = root.getAttribute("data-link-template");
            if (!helpful && template) {
              var link = buildLink(template, root.getAttribute("data-link-text") || template);
              if (link) {
                note.appendChild(document.createTextNode(" "));
                note.appendChild(link);
              }
            }
            note.hidden = false;
          }

          function bind() {
            var roots = document.querySelectorAll("[data-nd-feedback]");
            for (var i = 0; i < roots.length; i++) {
              var root = roots[i];
              if (root.dataset[BOUND]) {
                continue;
              }
              root.dataset[BOUND] = "1";
              var buttons = root.querySelectorAll("[data-nd-feedback-value]");
              for (var j = 0; j < buttons.length; j++) {
                buttons[j].addEventListener("click", (function (r, b) {
                  return function () {
                    answer(r, b.getAttribute("data-nd-feedback-value") === "1", b);
                  };
                })(root, buttons[j]));
              }
            }
          }

          if (document.readyState === "loading") {
            document.addEventListener("DOMContentLoaded", bind);
          } else {
            bind();
          }
          document.addEventListener("nstd:page-load", bind);
        })();
        """u8;
}
