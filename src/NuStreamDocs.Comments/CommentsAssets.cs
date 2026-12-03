// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Comments;

/// <summary>Stylesheet and script shipped with the giscus comments. The script loads giscus on each page and keeps its theme in step with the site.</summary>
internal static class CommentsAssets
{
    /// <summary>Gets the stylesheet.</summary>
    public static ReadOnlySpan<byte> Css =>
        """
        .nd-comments{margin:2.5em 0 1em;padding-top:1rem;border-top:1px solid var(--md-sys-color-outline-variant,rgba(0,0,0,.12))}
        .nd-comments .giscus,.nd-comments .giscus-frame{width:100%}
        .nd-comments .giscus-frame{border:0;color-scheme:normal}
        """u8;

    /// <summary>Gets the script.</summary>
    public static ReadOnlySpan<byte> Script =>
        """
        (function () {
          "use strict";
          var GISCUS_ORIGIN = "https://giscus.app";
          var CLIENT_URL = GISCUS_ORIGIN + "/client.js";
          var COPIED = [
            "data-repo", "data-repo-id", "data-category", "data-category-id", "data-mapping", "data-strict",
            "data-reactions-enabled", "data-input-position", "data-lang", "data-loading"
          ];
          var PREFERRED = "preferred_color_scheme";

          // The Material themes keep the scheme (default or slate) on the html element, the body, or both.
          function siteScheme() {
            var holders = [document.body, document.documentElement];
            for (var i = 0; i < holders.length; i++) {
              var value = holders[i] && holders[i].getAttribute("data-md-color-scheme");
              if (value) {
                return value === "slate" ? "dark" : "light";
              }
            }
            return window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
          }

          function themeFor(section) {
            var theme = section.getAttribute("data-nd-theme") || PREFERRED;
            var dark = section.getAttribute("data-nd-dark-theme");
            var scheme = siteScheme();
            if (theme === PREFERRED) {
              return scheme;
            }
            return scheme === "dark" && dark ? dark : theme;
          }

          function load(section) {
            if (section.getAttribute("data-nd-loaded")) {
              return;
            }
            section.setAttribute("data-nd-loaded", "1");
            var script = document.createElement("script");
            script.src = CLIENT_URL;
            script.async = true;
            script.crossOrigin = "anonymous";
            for (var i = 0; i < COPIED.length; i++) {
              var value = section.getAttribute(COPIED[i]);
              if (value !== null) {
                script.setAttribute(COPIED[i], value);
              }
            }
            script.setAttribute("data-theme", themeFor(section));
            script.setAttribute("data-emit-metadata", "0");
            section.appendChild(script);
          }

          function applyTheme() {
            var sections = document.querySelectorAll("[data-nd-comments]");
            for (var i = 0; i < sections.length; i++) {
              var frame = sections[i].querySelector("iframe.giscus-frame");
              if (frame && frame.contentWindow) {
                frame.contentWindow.postMessage(
                  { giscus: { setConfig: { theme: themeFor(sections[i]) } } },
                  GISCUS_ORIGIN
                );
              }
            }
          }

          function init() {
            var sections = document.querySelectorAll("[data-nd-comments]");
            for (var i = 0; i < sections.length; i++) {
              load(sections[i]);
            }
          }

          function watchScheme() {
            if (window.ndCommentsWatching) {
              return;
            }
            window.ndCommentsWatching = true;
            if (window.MutationObserver) {
              var observer = new MutationObserver(applyTheme);
              var options = { attributes: true, attributeFilter: ["data-md-color-scheme"] };
              observer.observe(document.documentElement, options);
              observer.observe(document.body, options);
            }
            if (window.matchMedia) {
              var query = window.matchMedia("(prefers-color-scheme: dark)");
              if (query.addEventListener) {
                query.addEventListener("change", applyTheme);
              }
            }
          }

          function start() {
            watchScheme();
            init();
          }

          if (document.readyState === "loading") {
            document.addEventListener("DOMContentLoaded", start);
          } else {
            start();
          }
          document.addEventListener("nstd:page-load", init);
        })();
        """u8;
}
