// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MarkdownExtensions.Tabs;

/// <summary>Content-tabs plugin — rewrites <c>=== "Title"</c> blocks into a radio-button-driven tabbed group.</summary>
[System.Diagnostics.DebuggerDisplay("TabsPlugin: {Name}")]
public sealed class TabsPlugin : IPagePreRenderPlugin, IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Stylesheet shipped with every site.</summary>
    private static readonly byte[] CssBytes =
    [
        .. """
           .tabbed-set{display:flex;flex-flow:row wrap;position:relative;margin:1em 0;border-radius:var(--md-sys-shape-corner-md,.5rem)}
           .tabbed-set>input{position:absolute;opacity:0;pointer-events:none}
           .tabbed-set>label{order:1;display:block;padding:.6em 1em;cursor:pointer;font-weight:700;
           border-bottom:2px solid transparent;color:var(--md-sys-color-on-surface-variant,inherit);opacity:.85}
           .tabbed-set>label:hover{color:var(--md-sys-color-on-surface,inherit);opacity:1}
           .tabbed-set>input:checked+label{border-bottom-color:var(--md-sys-color-primary,#1a73e8);color:var(--md-sys-color-primary,#1a73e8);opacity:1}
           .tabbed-set>.tabbed-content{order:99;flex-basis:100%;display:none;padding:.6em 1em;
           border-top:1px solid var(--md-sys-color-outline-variant,rgba(128,128,128,.2))}
           .tabbed-set>input:checked+label+.tabbed-content{display:block}
           """u8
    ];

    /// <summary>Script that links tabs sharing a label; shipped only when <see cref="TabsOptions.LinkTabs"/> is on.</summary>
    private static readonly byte[] LinkScriptBytes =
    [
        .. """
           (function(){
           if(window.__nstdTabsLink){return;}
           window.__nstdTabsLink=true;
           var KEY='nstd-tab-label';
           function sets(){return document.querySelectorAll('.tabbed-set');}
           function labelOf(input){var l=input.nextElementSibling;return l?l.textContent.trim():'';}
           function radios(set){return set.querySelectorAll(':scope > input[type=radio]');}
           function select(text,anchor){
             var before=anchor?anchor.getBoundingClientRect().top:0;
             var all=sets();
             for(var i=0;i<all.length;i++){
               var r=radios(all[i]);
               for(var j=0;j<r.length;j++){
                 if(labelOf(r[j])===text){if(!r[j].checked){r[j].checked=true;}break;}
               }
             }
             if(anchor){var d=anchor.getBoundingClientRect().top-before;if(d!==0){window.scrollBy(0,d);}}
           }
           function stored(){try{return window.localStorage.getItem(KEY);}catch(e){return null;}}
           function remember(text){try{window.localStorage.setItem(KEY,text);}catch(e){}}
           function apply(){var t=stored();if(t){select(t,null);}}
           document.addEventListener('change',function(e){
             var t=e.target;
             if(!t||t.type!=='radio'||!t.parentElement||!t.parentElement.classList.contains('tabbed-set')){return;}
             var text=labelOf(t);
             if(!text){return;}
             remember(text);
             select(text,t.nextElementSibling);
           });
           document.addEventListener('nstd:page-load',apply);
           apply();
           })();
           """u8
    ];

    /// <summary>Relative path for the css asset.</summary>
    private static readonly FilePath AssetFilePath = new("assets/extensions/tabs.css");

    /// <summary>Relative path for the link script asset.</summary>
    private static readonly FilePath LinkScriptFilePath = new("assets/extensions/tabs-link.js");

    /// <summary>Configured options.</summary>
    private readonly TabsOptions _options;

    /// <summary>Initializes a new instance of the <see cref="TabsPlugin"/> class with default options.</summary>
    public TabsPlugin()
        : this(TabsOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TabsPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is <c>null</c>.</exception>
    public TabsPlugin(TabsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "tabs"u8;

    /// <inheritdoc/>
    public PluginPriority PreRenderPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets =>
        _options.LinkTabs
            ? [(AssetFilePath, CssBytes), (LinkScriptFilePath, LinkScriptBytes)]
            : [(AssetFilePath, CssBytes)];

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => PageStylesheetPruner.PostRenderPriority;

    /// <summary>Gets the path the stylesheet link's <c>href</c> ends with.</summary>
    private static ReadOnlySpan<byte> StylesheetPath => "assets/extensions/tabs.css"u8;

    /// <summary>Gets the markup a tab group writes into the page body.</summary>
    private static ReadOnlySpan<byte> BodyMarker => "tabbed-set"u8;

    /// <summary>Gets the stylesheet link injected on every page.</summary>
    private static ReadOnlySpan<byte> LinkBytes => """<link rel="stylesheet" href="/assets/extensions/tabs.css">"""u8;

    /// <summary>Gets the script element injected on pages that contain tabs when linking is on.</summary>
    private static ReadOnlySpan<byte> ScriptBytes => """<script defer src="/assets/extensions/tabs-link.js"></script>"""u8;

    /// <summary>Gets the bytes that open the page body.</summary>
    private static ReadOnlySpan<byte> BodyOpen => "<body"u8;

    /// <summary>Gets the bytes that close the page head.</summary>
    private static ReadOnlySpan<byte> HeadClose => "</head>"u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> source) =>
        MarkdownMarkerProbes.HasTabsOpener(source);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PreRender(in PagePreRenderContext context) =>
        TabsRewriter.Rewrite(context.Source, context.Output);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(LinkBytes);

    /// <inheritdoc/>
    bool IPagePostRenderPlugin.NeedsRewrite(ReadOnlySpan<byte> html) =>
        PageStylesheetPruner.IsUnused(html, StylesheetPath, BodyMarker)
        || (_options.LinkTabs && NeedsLinkScript(html));

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        if (PageStylesheetPruner.IsUnused(context.Html, StylesheetPath, BodyMarker))
        {
            PageStylesheetPruner.WriteWithoutLink(context.Html, StylesheetPath, context.Output);
            return;
        }

        var html = context.Html;
        if (!_options.LinkTabs || !NeedsLinkScript(html))
        {
            context.Output.Write(html);
            return;
        }

        var headClose = html.IndexOf(HeadClose);
        context.Output.Write(html[..headClose]);
        context.Output.Write(ScriptBytes);
        context.Output.Write("\n"u8);
        context.Output.Write(html[headClose..]);
    }

    /// <summary>Returns true when the page has tab groups in its body and a head to put the script in.</summary>
    /// <param name="html">Rendered page HTML.</param>
    /// <returns>True when the link script should be added.</returns>
    private static bool NeedsLinkScript(ReadOnlySpan<byte> html)
    {
        var bodyStart = html.IndexOf(BodyOpen);
        return bodyStart >= 0
               && html[..bodyStart].IndexOf(HeadClose) >= 0
               && html[..bodyStart].IndexOf("tabs-link.js"u8) < 0
               && html[bodyStart..].IndexOf(BodyMarker) >= 0;
    }
}
