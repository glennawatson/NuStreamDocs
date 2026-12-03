// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.TableSort;

/// <summary>The client script and stylesheet that make table columns sortable.</summary>
internal static class TableSortAssets
{
    /// <summary>Gets the site-relative output path of the script.</summary>
    public static ReadOnlySpan<byte> ScriptPath => "assets/javascripts/nstd-table-sort.js"u8;

    /// <summary>Gets the site-relative output path of the stylesheet.</summary>
    public static ReadOnlySpan<byte> StylesheetPath => "assets/stylesheets/nstd-table-sort.css"u8;

    /// <summary>Gets the sorting script.</summary>
    public static ReadOnlySpan<byte> Script =>
        """
        /* NuStreamDocs table sort - turns the header cells of article tables into buttons that sort the rows.
           Options come from data attributes on this script tag: data-all, data-sortable-class, data-no-sort-class. */
        (function () {
          "use strict";

          var script = document.currentScript;
          var cfg = { all: true, sortable: "sortable", noSort: "no-sort" };
          if (script) {
            if (script.getAttribute("data-all") === "false") { cfg.all = false; }
            cfg.sortable = script.getAttribute("data-sortable-class") || cfg.sortable;
            cfg.noSort = script.getAttribute("data-no-sort-class") || cfg.noSort;
          }

          var NUMBER = /^[\s$£€¥~<>]*([+-]?\d[\d,]*(?:\.\d+)?|[+-]?\.\d+)/;
          var collator = typeof Intl !== "undefined" && Intl.Collator ? new Intl.Collator(undefined, { numeric: true, sensitivity: "base" }) : null;

          function cellText(row, index) {
            var cell = row.cells[index];
            if (!cell) { return ""; }
            var explicit = cell.getAttribute("data-sort");
            return (explicit !== null ? explicit : cell.textContent).replace(/−/g, "-").trim();
          }

          function parseNumber(text) {
            var m = NUMBER.exec(text);
            if (!m) { return NaN; }
            var n = parseFloat(m[1].replace(/,/g, ""));
            return isFinite(n) ? n : NaN;
          }

          function compareText(a, b) {
            return collator ? collator.compare(a, b) : a.localeCompare(b, undefined, { numeric: true, sensitivity: "base" });
          }

          function sortBody(body, index, ascending) {
            var rows = Array.prototype.slice.call(body.rows);
            var items = rows.map(function (row, position) {
              var text = cellText(row, index);
              return { row: row, text: text, num: parseNumber(text), position: position };
            });
            var numeric = items.every(function (item) { return item.text === "" || !isNaN(item.num); });
            var direction = ascending ? 1 : -1;
            items.sort(function (a, b) {
              if (a.text === "" || b.text === "") {
                if (a.text === b.text) { return a.position - b.position; }
                return a.text === "" ? 1 : -1;
              }
              var order = numeric ? a.num - b.num : compareText(a.text, b.text);
              return order !== 0 ? order * direction : a.position - b.position;
            });
            items.forEach(function (item) { body.appendChild(item.row); });
          }

          function sortTable(table, header, index) {
            var ascending = header.getAttribute("aria-sort") !== "ascending";
            Array.prototype.forEach.call(header.parentNode.cells, function (other) {
              if (other !== header && other.hasAttribute("aria-sort")) { other.setAttribute("aria-sort", "none"); }
            });
            header.setAttribute("aria-sort", ascending ? "ascending" : "descending");
            Array.prototype.forEach.call(table.tBodies, function (body) { sortBody(body, index, ascending); });
          }

          function makeSortable(table) {
            var headRow = table.tHead.rows[table.tHead.rows.length - 1];
            Array.prototype.forEach.call(headRow.cells, function (header, index) {
              if (header.querySelector("button")) { return; }
              var button = document.createElement("button");
              button.type = "button";
              button.className = "nstd-sort";
              while (header.firstChild) { button.appendChild(header.firstChild); }
              header.appendChild(button);
              header.setAttribute("aria-sort", "none");
              button.addEventListener("click", function () { sortTable(table, header, index); });
            });
            table.setAttribute("data-nstd-sortable", "");
          }

          function isEligible(table) {
            if (table.hasAttribute("data-nstd-sortable") || !table.tHead || !table.tHead.rows.length || !table.tBodies.length) { return false; }
            if (table.classList.contains(cfg.noSort)) { return false; }
            if (table.closest("header, nav, footer")) { return false; }
            return cfg.all || table.classList.contains(cfg.sortable);
          }

          function init() {
            Array.prototype.forEach.call(document.querySelectorAll("table"), function (table) {
              if (isEligible(table)) { makeSortable(table); }
            });
          }

          if (document.readyState === "loading") { document.addEventListener("DOMContentLoaded", init); } else { init(); }
          document.addEventListener("nstd:page-load", init);
        })();
        """u8;

    /// <summary>Gets the stylesheet for the header buttons and the sort indicator.</summary>
    public static ReadOnlySpan<byte> Stylesheet =>
        """
        table button.nstd-sort{all:unset;box-sizing:border-box;display:inline-flex;align-items:center;gap:.35em;cursor:pointer;font:inherit;color:inherit;text-align:inherit}
        table button.nstd-sort:focus-visible{outline:2px solid currentColor;outline-offset:2px}
        table button.nstd-sort::after{content:"\2195";opacity:.35;font-size:.85em}
        th[aria-sort="ascending"] button.nstd-sort::after{content:"\25B2";opacity:1}
        th[aria-sort="descending"] button.nstd-sort::after{content:"\25BC";opacity:1}
        """u8;
}
