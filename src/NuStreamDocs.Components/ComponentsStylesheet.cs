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
        .nd-card{position:relative;display:flex;flex-direction:column;gap:.5rem;padding:1.25rem;border-radius:.75rem;
        border:1px solid var(--md-sys-color-outline-variant,rgba(0,0,0,.12));background:var(--md-sys-color-surface-container-low,transparent)}
        .nd-card>*{margin:0}
        .nd-card__title{font-size:1.05em}
        .nd-card__link{color:inherit;text-decoration:none}
        .nd-card__link::after{content:"";position:absolute;inset:0;border-radius:inherit}
        .nd-card__link:focus-visible{outline:none}
        .nd-card a:not(.nd-card__link),.nd-card pre,.nd-card button{position:relative;z-index:1}
        .nd-card__links{display:flex;flex-wrap:wrap;gap:.35rem 1rem;margin-top:auto!important;font-size:.9em}
        .nd-card:has(.nd-card__link):hover{border-color:var(--md-sys-color-primary,currentColor)}
        .nd-card:has(.nd-card__link:focus-visible){outline:2px solid var(--md-sys-color-primary,currentColor);outline-offset:2px}
        .nd-card__image{width:2.5rem;height:2.5rem;object-fit:contain}
        .nd-card__icon,.nd-timeline__logo{display:inline-flex;flex:none;align-items:center;justify-content:center;width:2.5rem;height:2.5rem;
        border-radius:.6rem;background:var(--md-sys-color-secondary-container,rgba(0,0,0,.06));color:var(--md-sys-color-on-secondary-container,inherit);
        font-size:1.25em;font-weight:700}
        .nd-card__icon[data-text],.nd-timeline__logo[data-text]{font-size:.8em}
        .nd-card__meta{margin-top:auto!important;font-size:.85em;opacity:.75}
        .nd-pills{display:flex;flex-wrap:wrap;gap:.5rem;list-style:none;margin:.75em 0;padding:0}
        .nd-pills>li{margin:0}
        .nd-card .nd-pills{margin:auto 0 0}
        .nd-pill{display:inline-flex;align-items:center;gap:.4rem;padding:.2rem .65rem;border-radius:999px;font-size:.85em;color:inherit;text-decoration:none;
        border:1px solid var(--md-sys-color-outline-variant,rgba(0,0,0,.15))}
        a.nd-pill:hover{border-color:var(--md-sys-color-primary,currentColor)}
        .nd-pill b{font-weight:600}
        .nd-stats{display:grid;gap:1rem;grid-template-columns:repeat(auto-fit,minmax(min(100%,12rem),1fr));margin:1.5em 0}
        .nd-stat{display:flex;flex-direction:column;gap:.25rem;padding:1rem 1.25rem;border:1px solid var(--md-sys-color-outline-variant,rgba(0,0,0,.12));border-radius:.75rem}
        .nd-stat b{font-size:1.75em;line-height:1.2}
        .nd-timeline{list-style:none;margin:1.5em 0;padding:0}
        .nd-timeline__entry{display:flex;gap:1rem;align-items:flex-start;margin:0 0 1.5rem}
        .nd-timeline__body{flex:1;min-width:0}
        .nd-timeline__body>:first-child{margin-top:0}
        .nd-timeline__title{margin:0}
        .nd-timeline__when{margin:.1em 0 .5em;font-size:.85em;opacity:.75}
        .nd-hero{margin:1.5em 0 2.5em}
        .nd-hero>h1{margin-bottom:.4em}
        .nd-hero>p:not(.nd-buttons){max-width:42rem;font-size:1.2em;opacity:.85}
        .nd-buttons{display:flex;flex-wrap:wrap;gap:.75rem;margin:1.25em 0}
        .nd-button{display:inline-flex;align-items:center;gap:.5rem;padding:.55rem 1.25rem;border-radius:999px;font-weight:600;text-decoration:none;
        color:var(--md-sys-color-primary,inherit);border:1px solid var(--md-sys-color-outline,currentColor)}
        .nd-button:hover{background:var(--md-sys-color-surface-container-high,rgba(0,0,0,.06))}
        .nd-button--primary{color:var(--md-sys-color-on-primary,#fff);background:var(--md-sys-color-primary,#1a73e8);border-color:transparent}
        .nd-button--primary:hover{background:var(--md-sys-color-primary,#1a73e8);filter:brightness(1.1)}
        .nd-quote{margin:1.5em 0;padding:1rem 1.25rem;border-left:4px solid var(--md-sys-color-primary,currentColor);
        border-radius:0 .75rem .75rem 0;background:var(--md-sys-color-surface-container-low,rgba(0,0,0,.03))}
        .nd-quote blockquote{margin:0;padding:0;border:0}
        .nd-quote blockquote>:first-child{margin-top:0}
        .nd-quote__caption{margin-top:.5em;font-size:.85em;opacity:.8}
        .nd-quote__caption cite{font-style:normal;font-weight:600}
        """u8;
}
