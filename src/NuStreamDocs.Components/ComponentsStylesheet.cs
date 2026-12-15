// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Components;

/// <summary>Default styles for the components, built on the Material 3 theme's color tokens with plain fallbacks.</summary>
internal static class ComponentsStylesheet
{
    /// <summary>Gets the stylesheet's path in the output.</summary>
    public static ReadOnlySpan<byte> Path => "assets/extensions/components.css"u8;

    /// <summary>Gets the stylesheet.</summary>
    public static ReadOnlySpan<byte> Css =>
        """
        .nd-glyph{display:inline-flex;flex:none;width:1em;height:1em;vertical-align:-.125em;font-style:normal}
        .nd-glyph svg{width:100%;height:100%;fill:currentColor}
        .nd-cards{display:grid;gap:1rem;grid-template-columns:repeat(auto-fit,minmax(min(100%,16rem),1fr));margin:1.5em 0}
        .nd-cards--2{grid-template-columns:repeat(auto-fit,minmax(min(100%,22rem),1fr))}
        .nd-cards--3{grid-template-columns:repeat(auto-fit,minmax(min(100%,15rem),1fr))}
        .nd-cards--4{grid-template-columns:repeat(auto-fit,minmax(min(100%,12rem),1fr))}
        .nd-card{position:relative;display:flex;flex-direction:column;gap:.5rem;padding:1.25rem;border-radius:var(--md-sys-shape-corner-md,.75rem);
        border:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.2));background:var(--md-sys-color-surface-container-low,transparent)}
        .nd-card>*{margin:0}
        .nd-card__title{font-size:1.05em}
        .nd-card__link,.md-typeset a.nd-card__link{color:inherit;text-decoration:none}
        .nd-card__link:hover,.md-typeset a.nd-card__link:hover{color:inherit;text-decoration:none}
        .nd-card__link::after{content:"";position:absolute;inset:0;border-radius:inherit}
        .nd-card__link:focus-visible{outline:none}
        .nd-card a:not(.nd-card__link),.nd-card pre,.nd-card button{position:relative;z-index:1}
        .nd-card__links{display:flex;flex-wrap:wrap;gap:.35rem 1rem;margin-top:auto!important;font-size:.9em}
        .nd-card:has(.nd-card__link):hover{border-color:var(--md-sys-color-primary,currentColor)}
        .nd-card:has(.nd-card__link:focus-visible){outline:2px solid var(--md-sys-color-primary,currentColor);outline-offset:2px}
        .nd-card__image{width:2.5rem;height:2.5rem;object-fit:contain}
        .nd-card__icon,.nd-timeline__logo{display:inline-flex;flex:none;align-items:center;justify-content:center;width:2.5rem;height:2.5rem;
        border-radius:var(--md-sys-shape-corner-sm,.6rem);background:var(--md-sys-color-secondary-container,rgba(128,128,128,.12));color:var(--md-sys-color-on-secondary-container,inherit);
        font-size:1.25em;font-weight:700}
        .nd-card__icon[data-text],.nd-timeline__logo[data-text]{font-size:.8em}
        .nd-card__icon[data-image],.nd-timeline__logo[data-image]{width:auto;height:auto}
        .nd-badge__image{flex:none;aspect-ratio:1;object-fit:contain}
        .nd-card__meta{margin-top:auto!important;font-size:.85em}
        .nd-pills{display:flex;flex-wrap:wrap;gap:.5rem;list-style:none;margin:.75em 0;padding:0}
        .nd-pills>li{margin:0}
        .nd-card .nd-pills{margin:auto 0 0}
        .nd-pill,.md-typeset a.nd-pill{display:inline-flex;align-items:center;gap:.4rem;padding:.2rem .65rem;border-radius:var(--md-sys-shape-corner-full,9999px);
        font-size:.85em;color:inherit;text-decoration:none;border:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.25))}
        a.nd-pill:hover,.md-typeset a.nd-pill:hover{color:inherit;text-decoration:none;border-color:var(--md-sys-color-primary,currentColor)}
        .nd-pill b{font-weight:600}
        .nd-stats{display:grid;gap:1rem;grid-template-columns:repeat(auto-fit,minmax(min(100%,12rem),1fr));margin:1.5em 0}
        .nd-stat{display:flex;flex-direction:column;gap:.25rem;padding:1rem 1.25rem;border:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.2));
        border-radius:var(--md-sys-shape-corner-md,.75rem)}
        .nd-stat b{font-size:1.75em;line-height:1.2}
        .nd-timeline{list-style:none;margin:1.5em 0;padding:0}
        .nd-timeline__entry{display:flex;gap:1rem;align-items:flex-start;margin:0 0 1.5rem}
        .nd-timeline__body{flex:1;min-width:0}
        .nd-timeline__body>:first-child{margin-top:0}
        .nd-timeline__title{margin:0}
        .nd-timeline__when{margin:.1em 0 .5em;font-size:.85em;opacity:.75}
        .nd-hero{margin:1.5em 0 2.5em}
        .nd-hero>h1{margin-bottom:.4em}
        .nd-hero>p:not(.nd-buttons),.nd-hero__content>p:not(.nd-buttons){max-width:42rem;font-size:1.2em;opacity:.85}
        .nd-hero--media{display:grid;gap:2rem;align-items:center}
        @media (min-width:60em){.nd-hero--media{grid-template-columns:minmax(0,1.4fr) minmax(0,1fr)}}
        .nd-hero__content>h1{margin-bottom:.4em}
        .nd-hero__image{justify-self:center;width:min(18rem,70vw);height:auto}
        .nd-hero__media{display:flex;flex-direction:column;align-items:center;min-width:0}
        .nd-hero__media>.nd-pills{justify-content:center}
        .nd-buttons{display:flex;flex-wrap:wrap;gap:.75rem;margin:1.25em 0}
        .nd-button,.md-typeset a.nd-button{display:inline-flex;align-items:center;gap:.5rem;padding:.55rem 1.25rem;border-radius:var(--md-sys-shape-corner-full,9999px);
        font-weight:600;text-decoration:none;color:var(--md-sys-color-primary,inherit);border:1px solid var(--md-sys-color-outline,currentColor)}
        .nd-button:hover,.md-typeset a.nd-button:hover{text-decoration:none;color:var(--md-sys-color-primary,inherit);
        background:var(--md-sys-color-surface-container-high,rgba(128,128,128,.12))}
        .nd-button--primary,.md-typeset a.nd-button--primary{color:var(--md-sys-color-on-primary,#fff);background:var(--md-sys-color-primary,#1a73e8);border-color:transparent}
        .nd-button--primary:hover,.md-typeset a.nd-button--primary:hover{text-decoration:none;
        background:var(--md-sys-color-primary-container,var(--md-sys-color-primary,#1a73e8));
        color:var(--md-sys-color-on-primary-container,var(--md-sys-color-on-primary,#fff));border-color:transparent}
        .nd-quote{margin:1.5em 0;padding:1rem 1.25rem;border-left:4px solid var(--md-sys-color-primary,currentColor);
        border-radius:0 var(--md-sys-shape-corner-md,.75rem) var(--md-sys-shape-corner-md,.75rem) 0;background:var(--md-sys-color-surface-container-low,rgba(128,128,128,.06))}
        .nd-quote blockquote{margin:0;padding:0;border:0}
        .nd-quote blockquote>:first-child{margin-top:0}
        .nd-quote__caption{margin-top:.5em;font-size:.85em;opacity:.8}
        .nd-quote__caption cite{font-style:normal;font-weight:600}
        .nd-steps>ol{list-style:none;counter-reset:nd-step;margin-left:0;padding-left:0}
        .nd-steps>ol>li{position:relative;counter-increment:nd-step;margin:0;padding:0 0 1.25rem 2.75rem}
        .nd-steps>ol>li::before{content:counter(nd-step);position:absolute;left:0;top:0;display:flex;align-items:center;justify-content:center;
        width:1.9rem;height:1.9rem;border-radius:50%;font-size:.85em;font-weight:700;
        background:var(--md-sys-color-secondary-container,rgba(128,128,128,.15));color:var(--md-sys-color-on-secondary-container,inherit)}
        .nd-steps>ol>li::after{content:"";position:absolute;left:.9rem;top:2.2rem;bottom:.3rem;width:2px;
        background:var(--md-sys-color-outline-variant,rgba(128,128,128,.2))}
        .nd-steps>ol>li:last-child::after{display:none}
        .nd-steps>ol>li>:first-child{margin-top:.2rem}
        .nd-gallery>ul{display:grid;gap:.75rem;grid-template-columns:repeat(auto-fill,minmax(min(100%,14rem),1fr));list-style:none;margin:1.5em 0;padding:0}
        .nd-gallery--2>ul{grid-template-columns:repeat(auto-fill,minmax(min(100%,20rem),1fr))}
        .nd-gallery--4>ul{grid-template-columns:repeat(auto-fill,minmax(min(100%,10rem),1fr))}
        .nd-gallery>ul>li{margin:0}
        .nd-gallery>ul>li>p,.nd-gallery figure{margin:0}
        .nd-gallery img{display:block;width:100%;height:auto;aspect-ratio:4/3;object-fit:cover;border-radius:var(--md-sys-shape-corner-sm,.6rem)}
        .nd-gallery figcaption{margin-top:.35rem;font-size:.85em;opacity:.8}
        .nd-specs{margin:1.5em 0;padding:1rem 1.25rem;border-radius:var(--md-sys-shape-corner-md,.75rem);
        border:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.2));background:var(--md-sys-color-surface-container-low,transparent)}
        .nd-specs__title{margin:0 0 .5rem!important;font-weight:700}
        .nd-specs dl{display:grid;grid-template-columns:auto 1fr;gap:.35rem 1.25rem;margin:0}
        .nd-specs dt{margin:0;font-weight:600;opacity:.8}
        .nd-specs dd{margin:0}
        .nd-file-tree{margin:1.5em 0;padding:.75rem 1rem;border-radius:var(--md-sys-shape-corner-md,.75rem);
        font-family:var(--md-code-font,var(--md-code-font-family,ui-monospace,monospace));font-size:.85em;
        border:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.2));background:var(--md-sys-color-surface-container-low,transparent)}
        .nd-file-tree ul{list-style:none;margin:0;padding:0}
        .nd-file-tree ul ul{margin-left:.55rem;padding-left:.9rem;border-left:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.2))}
        .nd-file-tree li{margin:.15rem 0}
        .nd-file-tree summary{cursor:pointer;list-style:none}
        .nd-file-tree summary::-webkit-details-marker{display:none}
        .nd-file-tree__name::before{content:"";display:inline-block;width:1em;height:1em;margin-right:.4rem;vertical-align:-.15em;background:currentColor;opacity:.7;
        -webkit-mask:var(--nd-file-icon) center/contain no-repeat;mask:var(--nd-file-icon) center/contain no-repeat}
        .nd-file-tree{
        --nd-file-icon:url('data:image/svg+xml,<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><path d="M6 2h8l6 6v14H4V2z"/></svg>')}
        .nd-file-tree__folder>.nd-file-tree__name,.nd-file-tree__folder>details>summary>.nd-file-tree__name{
        --nd-file-icon:url('data:image/svg+xml,<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><path d="M10 4H2v16h20V6H12z"/></svg>')}
        .nd-file-tree__more>.nd-file-tree__name::before{display:none}
        strong.nd-file-tree__name{color:var(--md-sys-color-primary,inherit)}
        .nd-file-tree__note{margin-left:.75rem;font-family:var(--md-text-font,var(--md-text-font-family,inherit));opacity:.7}
        .nd-verdict{margin:2em 0;padding:1.25rem 1.5rem;border-radius:var(--md-sys-shape-corner-md,.75rem);
        border:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.2));background:var(--md-sys-color-surface-container-low,transparent)}
        .nd-verdict__head{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:.5rem 1rem}
        .nd-verdict__title{margin:0!important;font-size:1.25em;font-weight:700}
        .nd-verdict__rating{display:inline-flex;align-items:center;gap:.5rem;margin:0!important}
        .nd-verdict__stars{display:inline-flex;gap:.1rem;font-size:1.25em;line-height:1}
        .nd-star::before{content:"\2605";color:var(--md-sys-color-outline-variant,rgba(128,128,128,.35))}
        .nd-star--full::before{color:var(--nd-star-color,#f5a623)}
        .nd-star--half::before{background:linear-gradient(90deg,var(--nd-star-color,#f5a623) 50%,var(--md-sys-color-outline-variant,rgba(128,128,128,.35)) 50%);
        -webkit-background-clip:text;background-clip:text;color:transparent}
        .nd-verdict__lists{display:grid;gap:1rem;grid-template-columns:repeat(auto-fit,minmax(min(100%,14rem),1fr));margin-top:1rem}
        .nd-verdict__list-title{margin:0 0 .35rem!important;font-weight:700}
        .nd-verdict__lists ul{margin:0;padding-left:1.25rem}
        .nd-verdict__pros .nd-verdict__list-title{color:var(--nd-pros-color,#2e7d32)}
        .nd-verdict__cons .nd-verdict__list-title{color:var(--nd-cons-color,#c62828)}
        """u8;
}
