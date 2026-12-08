// Wirt fuer den TOAST UI Editor (wwwroot/vendor/toastui) - der Editor, der Markdown im WYSIWYG-Modus
// bearbeitet und trotzdem Markdown speichert. Angesprochen wird er ausschliesslich ueber
// SharedComponents/MarkdownEditor.razor.
//
// Fuenf Entscheidungen, die man hier sehen soll:
//
// 1. **Ein ES-Modul, kein Host-Skript.** Die Komponente holt es per `import()` beim ersten Aufbau
//    (derselbe Weg wie FileUpload/FileDownload nebenan). Damit waechst der Initial-Load einer
//    Anwendung durch diese Datei um NICHTS - wer nie ein Markdown-Feld oeffnet, laedt weder sie noch
//    den Editor dahinter. Ein Modul hat ausserdem seinen eigenen Geltungsbereich; der frueher noetige
//    IIFE-Mantel entfaellt.
// 2. **Der Editor selbst wird nachgeladen.** Das Bundle bringt rund 700 KB (js+css) mit und kommt
//    erst beim ersten init().
// 3. **UMD neben einem AMD-Loader.** Die Host-Seite bindet fuer den CodeEditor Monacos `loader.js`
//    ein, und der setzt ein globales `define` mit `define.amd`. Das TOAST-UI-Bundle prueft genau
//    darauf, bevor es `window.toastui` setzt - es meldete sich sonst bei Monacos Loader an und
//    `toastui` bliebe undefiniert. Deshalb wird `define` fuer die Dauer des Ladens weggenommen.
// 4. **Der Editor besitzt seinen Text.** Blazor bekommt ihn gebuendelt (DEBOUNCE_MS) und beim
//    Verlassen des Feldes, nicht bei jedem Tastendruck - unter Blazor Server waere das ein
//    Server-Roundtrip je Zeichen.
// 5. **`resource:`-Bilder werden nur fuer die ANZEIGE aufgeloest**, siehe fixImages().

const DEBOUNCE_MS = 600;

// Nur Werkzeuge, die auch etwas Sinnvolles tun. Das eingebaute Bild-Werkzeug fehlt bewusst: es laedt
// in keine Ablage hoch, sondern setzt eine blob:-Adresse, die nach dem Neuladen der Seite kaputt ist -
// ohne dass es beim Erfassen aufgefallen waere. An seiner Stelle steht der Ressourcen-Knopf (siehe
// buildPickerButtons), der in die Bibliothek greift.
const TOOLBAR = [
    ['heading', 'bold', 'italic', 'strike'],
    ['hr', 'quote'],
    ['ul', 'ol', 'indent', 'outdent'],
    ['table', 'link'],
    ['code', 'codeblock']
];

// Alle Editoren dieses Moduls, nach der Id ihres Wirtselements. Modul-Geltungsbereich: nach aussen
// sichtbar ist allein, was unten exportiert wird.
const editors = {};

let loadPromise = null;

function loadStylesheet(href) {
    return new Promise((resolve, reject) => {
        if (document.querySelector(`link[href="${href}"]`)) {
            resolve();
            return;
        }
        const link = document.createElement('link');
        link.rel = 'stylesheet';
        link.href = href;
        link.onload = () => resolve();
        link.onerror = () => reject(new Error(`Stylesheet could not be loaded: ${href}`));
        document.head.appendChild(link);
    });
}

function loadScript(src) {
    return new Promise((resolve, reject) => {
        if (document.querySelector(`script[src="${src}"]`)) {
            resolve();
            return;
        }
        const script = document.createElement('script');
        script.src = src;
        script.onload = () => resolve();
        script.onerror = () => reject(new Error(`Script could not be loaded: ${src}`));
        document.head.appendChild(script);
    });
}

// Laedt ein UMD-Bundle so, dass es sich als GLOBAL registriert und nicht als AMD-Modul - siehe
// Punkt 3 im Kopf. Der bekannte Weg fuer UMD-Pakete neben einem AMD-Loader; die Alternative waere,
// den Editor ueber Monacos `require` zu ziehen - dann hinge er aber an fremder Ladeinfrastruktur.
function loadScriptAsGlobal(src) {
    const previousDefine = window.define;
    const hasAmd = typeof previousDefine === 'function' && previousDefine.amd;
    if (hasAmd) {
        window.define = undefined;
    }

    return loadScript(src).finally(() => {
        if (hasAmd) {
            window.define = previousDefine;
        }
    });
}

// assets = { css, darkCss, js, languageJs } - fertige Adressen aus der Komponente. Dieses Modul baut
// KEINE Pfade zusammen: im PathSegment-Modus setzt der Wirt ein <base href="/{tenant}/">, an dem ein
// selbstgebauter absoluter Pfad vorbeizielt.
async function ensureEditorLoaded(assets) {
    if (!loadPromise) {
        loadPromise = (async () => {
            await loadStylesheet(assets.css);
            if (assets.darkCss) {
                // Beide Themen immer laden: das dunkle greift nur unter .toastui-editor-dark, und so
                // kostet ein Themenwechsel zur Laufzeit keinen zweiten Ladevorgang.
                await loadStylesheet(assets.darkCss);
            }
            await loadScriptAsGlobal(assets.js);

            if (typeof window.toastui === 'undefined' || typeof window.toastui.Editor !== 'function') {
                // Geladen, aber nicht angekommen. Ohne diese Pruefung fiele es erst beim Aufbau als
                // ReferenceError auf, und die Meldung nennte nicht den Grund.
                throw new Error('The TOAST UI bundle was loaded but did not register as window.toastui '
                    + '(foreign AMD loader?).');
            }
        })();
    }

    try {
        await loadPromise;
    } catch (e) {
        // Ein gescheiterter Versuch darf den naechsten nicht auf ewig vergiften: das Versprechen
        // bliebe sonst als abgelehnt stehen, und jeder weitere Editor scheiterte mit, selbst wenn die
        // Ursache behoben waere.
        loadPromise = null;
        throw e;
    }

    if (assets.languageJs) {
        try {
            // Auch die Sprachdateien sind UMD - dasselbe Spiel mit `define`. Sie greifen ausserdem auf
            // root["toastui"]["Editor"] zu, muessen also NACH dem Bundle kommen; das tun sie hier.
            await loadScriptAsGlobal(assets.languageJs);
        } catch (e) {
            // Fehlende Uebersetzung ist kein Grund, den Editor nicht anzuzeigen - er spricht dann
            // englisch. Nur wissen soll man es.
            console.warn('[ITV] Markdown editor: language file missing:', assets.languageJs, e);
        }
    }
}

/**
 * Ob die Oberflaeche gerade dunkel ist.
 *
 * Gemessen statt erfragt: MudBlazor fuehrt seinen Dunkel-Modus im ThemeProvider, und den bis in jede
 * Maske durchzureichen, die ein Markdown-Feld enthaelt, waere ein Parameter, den jeder Aufrufer
 * vergessen kann. Die Helligkeit der Seitenfarbe ist dieselbe Auskunft, nur ohne Verdrahtung.
 * Wer es genau wissen muss, setzt den Parameter Dark der Komponente.
 */
function detectDark() {
    try {
        const color = window.getComputedStyle(document.body).backgroundColor || '';
        const parts = color.match(/\d+(\.\d+)?/g);
        if (!parts || parts.length < 3) {
            return false;
        }
        const luminance = (0.299 * +parts[0] + 0.587 * +parts[1] + 0.114 * +parts[2]) / 255;
        return luminance < 0.5;
    } catch (e) {
        console.warn('[ITV] Markdown editor could not determine the surface brightness:', e);
        return false;
    }
}

/**
 * Loest eine Schema-Adresse (`resource:name`) an der Praefix-Tabelle auf, oder liefert null.
 * schemes = { "resource:": "/{tenant}/help/res/" }
 */
function resolveUrl(url, schemes) {
    if (!url || !schemes) {
        return null;
    }
    for (const scheme of Object.keys(schemes)) {
        if (url.toLowerCase().startsWith(scheme.toLowerCase())) {
            const name = url.substring(scheme.length).trim().replace(/^\/+/, '');
            return name ? schemes[scheme] + encodeURIComponent(name) : null;
        }
    }
    return null;
}

/**
 * Loest `resource:`-Bilder fuer die ANZEIGE auf - im WYSIWYG wie in der Markdown-Vorschau.
 *
 * **Warum das den gespeicherten Text nicht anfasst:** der Editor rendert Bilder im WYSIWYG ueber eine
 * ProseMirror-NodeView OHNE contentDOM. Fuer die ignoriert ProseMirror DOM-Aenderungen (Voreinstellung
 * von ignoreMutation), und `getMarkdown()` serialisiert ohnehin aus den Knoten-Attributen
 * (`imageUrl`), nicht aus dem DOM. Im Text steht also weiter `resource:name` - nur das <img> zeigt
 * auf den echten Endpunkt.
 *
 * Die urspruengliche Adresse bleibt in data-itv-src stehen: ohne sie wuerde der zweite Durchlauf die
 * bereits aufgeloeste Adresse nicht mehr wiedererkennen.
 */
function fixImages(root, ctx) {
    if (!root || !ctx) {
        return;
    }
    root.querySelectorAll('img').forEach(img => {
        const raw = img.getAttribute('data-itv-src') || img.getAttribute('src') || '';
        const base = splitSize(raw).url;
        const resolved = resolveUrl(base, ctx.schemes) || resolveOnServer(base, ctx);
        if (resolved && img.getAttribute('src') !== resolved) {
            img.setAttribute('data-itv-src', raw);
            img.setAttribute('src', resolved);
        }
    });
}

/**
 * Verweise, die nur der Server aufloesen kann (`file:Modul/Zweck/Id` braucht ein frisch erzeugtes Token):
 * einmal je Verweis nachfragen, die Antwort merken und danach neu durchlaufen. Bis dahin bleibt das Bild leer.
 * Liefert die Adresse, wenn sie schon bekannt ist, sonst null.
 */
function resolveOnServer(url, ctx) {
    if (!url || !ctx.resolveSchemes || ctx.resolveSchemes.length === 0 || !ctx.dotNetRef) {
        return null;
    }
    const lower = url.toLowerCase();
    if (!ctx.resolveSchemes.some(s => lower.startsWith(s.toLowerCase()))) {
        return null;
    }
    if (ctx.cache.has(url)) {
        return ctx.cache.get(url);
    }
    if (!ctx.pending.has(url)) {
        ctx.pending.add(url);
        ctx.dotNetRef.invokeMethodAsync('ResolveResourceUrl', url)
            .then(resolved => {
                ctx.cache.set(url, resolved || null);
                if (resolved) {
                    fixImages(ctx.root, ctx);
                }
            })
            .catch(e => console.warn('[ITV] Markdown editor could not resolve ' + url + ':', e))
            .finally(() => ctx.pending.delete(url));
    }
    return null;
}

/**
 * Bildgroesse im Text (Leitfaden §146): Anhang `#size=25|50|75` an der Adresse, Prozent der Feldbreite.
 * Ohne Anhang Originalgroesse (hoechstens feldbreit). Dieselbe Regel steht in MarkdownImageSize (C#).
 */
const IMAGE_SIZES = [25, 50, 75];
const SIZE_MARKER = '#size=';

function splitSize(url) {
    const value = url || '';
    const at = value.toLowerCase().lastIndexOf(SIZE_MARKER);
    if (at < 0) {
        return { url: value, size: null };
    }
    const tail = value.substring(at + SIZE_MARKER.length);
    const size = /^\d+$/.test(tail) ? parseInt(tail, 10) : NaN;
    return IMAGE_SIZES.includes(size) ? { url: value.substring(0, at), size: size } : { url: value, size: null };
}

function withSize(url, size) {
    const base = splitSize(url).url;
    return IMAGE_SIZES.includes(size) ? base + SIZE_MARKER + size : base;
}

function sizeClass(size) {
    return size ? 'itv-md-img-' + size : null;
}

/**
 * Kleine Leiste neben einem angeklickten Bild im WYSIWYG: Stufen 25/50/75 % und Original. Die Wahl aendert die
 * Adresse am Knoten (imageUrl) - also den Text, nicht nur die Anzeige.
 */
let openSizeBar = null;

function closeSizeBar() {
    if (openSizeBar) {
        openSizeBar.remove();
        openSizeBar = null;
    }
}

function showSizeBar(img, current, choose, pointer) {
    closeSizeBar();
    const bar = document.createElement('div');
    bar.className = 'itv-md-img-size';
    const options = IMAGE_SIZES.map(s => ({ size: s, label: s + ' %' })).concat([{ size: null, label: 'Original' }]);
    options.forEach(o => {
        const button = document.createElement('button');
        button.type = 'button';
        button.textContent = o.label;
        if (o.size === current) {
            button.classList.add('itv-md-img-size-active');
        }
        // mousedown statt click und ohne Fokuswechsel: der Editor soll seine Auswahl behalten.
        button.addEventListener('mousedown', e => {
            e.preventDefault();
            e.stopPropagation();
            closeSizeBar();
            choose(o.size);
        });
        bar.appendChild(button);
    });
    // An der Mausposition, nicht an der Oberkante des Bildes: die kann bei einem grossen Bild ausserhalb des
    // sichtbaren Bereichs liegen. Erst einhaengen, dann messen und in den sichtbaren Bereich schieben.
    const rect = img.getBoundingClientRect();
    const x = pointer && Number.isFinite(pointer.clientX) ? pointer.clientX : rect.left;
    const y = pointer && Number.isFinite(pointer.clientY) ? pointer.clientY : rect.top;
    bar.style.left = '0px';
    bar.style.top = '0px';
    document.body.appendChild(bar);
    const margin = 4;
    const width = bar.offsetWidth;
    const height = bar.offsetHeight;
    const left = Math.min(Math.max(margin, x - width / 2), window.innerWidth - width - margin);
    // Lieber ueber dem Zeiger (verdeckt nicht, worauf man gerade schaut); passt es nicht, darunter.
    const above = y - height - 8;
    const top = above >= margin ? above : Math.min(y + 12, window.innerHeight - height - margin);
    bar.style.left = Math.max(margin, left) + 'px';
    bar.style.top = Math.max(margin, top) + 'px';
    openSizeBar = bar;

    const dismiss = e => {
        if (!openSizeBar || (e.type === 'mousedown' && openSizeBar.contains(e.target))) {
            return;
        }
        if (e.type === 'keydown' && e.key !== 'Escape') {
            return;
        }
        closeSizeBar();
        document.removeEventListener('mousedown', dismiss, true);
        document.removeEventListener('keydown', dismiss, true);
        window.removeEventListener('scroll', dismiss, true);
    };
    // Erst nach dem aktuellen Klick scharf schalten, sonst schloesse er die Leiste gleich wieder.
    window.setTimeout(() => {
        document.addEventListener('mousedown', dismiss, true);
        document.addEventListener('keydown', dismiss, true);
        window.addEventListener('scroll', dismiss, true);
    }, 0);
}

/** Fuer einen Attributwert in doppelten Anfuehrungszeichen. */
function escapeAttribute(value) {
    return String(value ?? '').replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
}

/** Ob url ein Verweis ist, den diese Seite aufloest (Praefix-Tabelle oder Server). */
function isReference(url, ctx) {
    if (!url || !ctx) {
        return false;
    }
    const lower = splitSize(url).url.toLowerCase();
    return (ctx.schemes && Object.keys(ctx.schemes).some(s => lower.startsWith(s.toLowerCase())))
        || ctx.resolveSchemes.some(s => lower.startsWith(s.toLowerCase()));
}

/**
 * Laesst Verweise (`resource:`, `file:`) gar nicht erst als src ins DOM.
 *
 * **Warum fixImages allein nicht reicht:** der Editor setzt `img.src = imageUrl` beim Erzeugen des Knotens,
 * und der Browser beginnt sofort zu laden - lange bevor der MutationObserver (gebuendelt ueber
 * requestAnimationFrame) die Adresse ersetzt. `file:Modul/Zweck/Id` wird dabei zu `file://modul/...`, eine
 * fehlschlagende Anfrage je Bild und Neuaufbau. Hier entsteht das <img> darum nur mit data-itv-src; die echte
 * Adresse setzt der Knoten selbst, sobald sie bekannt ist, sonst fixImages nach der Antwort des Servers.
 *
 * - WYSIWYG: eigene NodeView fuer `image`. Der Text bleibt unberuehrt - serialisiert wird aus den
 *   Knoten-Attributen, nicht aus dem DOM (siehe fixImages).
 * - Markdown-Vorschau: eigener HTML-Renderer fuer Bilder.
 */
function referenceImagePlugin(ctx) {
    const resolvedNow = url => resolveUrl(url, ctx.schemes) || resolveOnServer(url, ctx);
    return () => ({
        wysiwygNodeViews: {
            image: (node, view, getPos) => {
                const img = document.createElement('img');
                const imageUrl = node.attrs.imageUrl || '';
                const { url, size } = splitSize(imageUrl);
                if (node.attrs.altText) {
                    img.setAttribute('alt', node.attrs.altText);
                }
                if (size) {
                    img.classList.add(sizeClass(size));
                }
                if (isReference(url, ctx)) {
                    img.setAttribute('data-itv-src', url);
                    const resolved = resolvedNow(url);
                    if (resolved) {
                        img.setAttribute('src', resolved);
                    }
                } else {
                    img.setAttribute('src', url);
                }
                if (!ctx.readOnly) {
                    img.classList.add('itv-md-img-sizable');
                    img.addEventListener('click', e => showSizeBar(img, size, chosen => {
                        const pos = typeof getPos === 'function' ? getPos() : undefined;
                        if (pos === undefined || pos === null) {
                            console.warn('[ITV] Markdown editor: image position unknown, size not changed.');
                            return;
                        }
                        const current = view.state.doc.nodeAt(pos);
                        if (!current || current.type.name !== 'image') {
                            console.warn('[ITV] Markdown editor: image node moved, size not changed.');
                            return;
                        }
                        view.dispatch(view.state.tr.setNodeMarkup(pos, null,
                            Object.assign({}, current.attrs, { imageUrl: withSize(current.attrs.imageUrl, chosen) })));
                    }, e));
                }
                // Das src setzen wir selbst (auch fixImages spaeter) - keine Aenderung am Dokument.
                return { dom: img, ignoreMutation: () => true, destroy: closeSizeBar };
            }
        },
        toHTMLRenderers: {
            image: (node, context) => {
                const { url, size } = splitSize(node.destination || '');
                const alt = context.getChildrenText(node);
                context.skipChildren();
                const attributes = { alt: alt };
                if (isReference(url, ctx)) {
                    attributes['data-itv-src'] = url;
                    const resolved = resolvedNow(url);
                    if (resolved) {
                        attributes.src = resolved;
                    }
                } else {
                    attributes.src = url;
                }
                if (node.title) {
                    attributes.title = node.title;
                }
                // Der HTML-Puffer des Editors schreibt Attributwerte unveraendert zwischen Anfuehrungszeichen.
                Object.keys(attributes).forEach(k => attributes[k] = escapeAttribute(attributes[k]));
                const token = { type: 'openTag', tagName: 'img', selfClose: true, attributes: attributes };
                if (size) {
                    token.classNames = [sizeClass(size)];
                }
                return token;
            }
        }
    });
}

/**
 * Haelt fixImages an der Anzeige dran: der Editor baut seinen Inhalt beim Tippen staendig neu auf.
 * Gebuendelt ueber requestAnimationFrame - eine Bearbeitung loest Dutzende Mutationen aus, und jede
 * einzeln zu beantworten hiesse, den Baum Dutzende Male zu durchlaufen.
 */
function observeImages(root, ctx) {
    ctx.root = root;
    let scheduled = false;
    const observer = new MutationObserver(() => {
        if (scheduled) {
            return;
        }
        scheduled = true;
        window.requestAnimationFrame(() => {
            scheduled = false;
            fixImages(root, ctx);
        });
    });
    observer.observe(root, { childList: true, subtree: true, attributes: true, attributeFilter: ['src'] });
    fixImages(root, ctx);
    return observer;
}

/**
 * Setzt einen ausgewaehlten Verweis ueber die BEFEHLE des Editors ein - reference = {kind, url, text}.
 *
 * **Und nicht ueber insertText.** Das schiebt in beiden Modi bloss Text an die Einfuegemarke
 * (`replaceSelection` legt einen Text-Knoten an). Im Quelltext-Modus faellt das nicht auf, im
 * WYSIWYG-Modus steht der Verweis danach als Text im Dokument - und beim Serialisieren escaped der
 * Editor die Sonderzeichen (`!\[name\](resource:name)`). Im fertigen Dokument erscheint dann statt
 * des Bildes sein Alt-Text, und wer den Fehler sucht, sieht im Quelltext etwas, das fast richtig
 * aussieht.
 *
 * `exec` geht dagegen an den Befehl der jeweiligen Betriebsart: im Quelltext-Modus schreibt der rohes
 * Markdown, im WYSIWYG-Modus legt er einen echten Bild- bzw. Verweis-Knoten an. Beide escapen nur den
 * Alt-/Verweistext, wie es sich gehoert.
 */
function applyReference(editor, reference) {
    const url = reference.url || '';
    const text = reference.text || '';
    if (!url) {
        return;
    }

    if (reference.kind === 'Image') {
        editor.exec('addImage', { imageUrl: url, altText: text });
    } else {
        editor.exec('addLink', { linkUrl: url, linkText: text });
    }

    editor.focus();
}

/**
 * Baut die Knoepfe fuer die Ressourcen-Auswahl als eigene Werkzeugleisten-Eintraege.
 *
 * Bewusst IN der Leiste und nicht daneben: ein Knopf ausserhalb des Editors sieht aus wie eine
 * Eigenschaft der Maske, nicht wie eines des Textes - und sitzt bei zwei Editoren untereinander
 * am falschen.
 */
function buildPickerButtons(pickers, onPick) {
    return pickers.map(p => {
        const button = document.createElement('button');
        button.type = 'button';
        // Die Symbole der Leiste kommen aus einer Sprite-Datei des Editors, angesprochen ueber die
        // Klasse. Fuer "aus der Bibliothek" gibt es keines - genommen wird deshalb das des
        // eingebauten Bild- bzw. Verweis-Werkzeugs, das hier ersetzt wird; die Bedeutung traegt der
        // Tooltip. Ein eigenes Symbol hiesse, eine zweite Symbolquelle einzufuehren.
        button.className = 'toastui-editor-toolbar-icons itv-md-picker '
            + (p.kind === 'Video' ? 'link' : 'image');
        button.style.margin = '0';
        button.addEventListener('click', () => onPick(p.kind));
        return { name: 'itvPick' + p.kind, tooltip: p.tooltip || p.kind, el: button };
    });
}

const FULLSCREEN_ICON = '<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true">'
    + '<path fill="currentColor" d="M7 14H5v5h5v-2H7v-3zm-2-4h2V7h3V5H5v5zm12 7h-3v2h5v-5h-2v3zM14 5v2h3v3h2V5h-5z"/></svg>';
const FULLSCREEN_EXIT_ICON = '<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true">'
    + '<path fill="currentColor" d="M5 16h3v3h2v-5H5v2zm3-8H5v2h5V5H8v3zm6 11h2v-3h3v-2h-5v5zm2-11V5h-2v5h5V8h-3z"/></svg>';

/**
 * Das naechste Vorfahren-Element, an dem position:fixed haengen bliebe (transform, filter, perspective,
 * contain, will-change). Ein Mud-Dialog ist so eines: darin wuerde "fixed" nur den Dialog fuellen - und weil
 * der Editor dabei aus dem Fluss faellt, schrumpft ein inhaltsgrosser Dialog sogar.
 */
function fixedContainingBlock(element) {
    for (let node = element.parentElement; node && node !== document.documentElement; node = node.parentElement) {
        const style = window.getComputedStyle(node);
        if ((style.transform && style.transform !== 'none')
            || (style.filter && style.filter !== 'none')
            || (style.perspective && style.perspective !== 'none')
            || (style.backdropFilter && style.backdropFilter !== 'none')
            || /paint|layout|strict|content/.test(style.contain || '')
            || /transform|perspective|filter/.test(style.willChange || '')) {
            return node;
        }
    }
    return null;
}

/**
 * Eine CSS-Laenge (900px, 75vh, calc(...)) in Pixel - gemessen an einem unsichtbaren Element, damit der Browser
 * rechnet und nicht dieses Skript. Liefert null, wenn die Laenge nicht gilt.
 */
function lengthInPixels(value) {
    if (!value) {
        return null;
    }
    const probe = document.createElement('div');
    probe.style.position = 'absolute';
    probe.style.visibility = 'hidden';
    probe.style.height = value;
    if (!probe.style.height) {
        console.warn('[ITV] Markdown editor: invalid full-screen size ' + value + ', ignored.');
        return null;
    }
    document.body.appendChild(probe);
    const pixels = probe.getBoundingClientRect().height;
    probe.remove();
    return pixels;
}

/**
 * Hoehe im Vollbild, IMMER in Pixel an den Editor. Er setzt sie selbst am Wirtselement (ueberschreibt also
 * jede eigene Angabe dort) und leitet daraus seine Mindesthoehe ab - aus "100%" machte er 100 - 75 = 25px.
 */
function applyFullscreenHeight(entry) {
    if (entry.inPlace) {
        const wanted = lengthInPixels(entry.fullscreenMinHeight);
        entry.editor.setHeight(Math.round(Math.max(entry.normalHeightPx, wanted || 0)) + 'px');
    } else {
        // position:fixed, box-sizing:border-box: die Hoehe am Wirtselement schliesst seinen Rand ein, also das
        // ganze Fenster.
        entry.editor.setHeight(Math.round(window.innerHeight) + 'px');
    }
}

/**
 * Vollbild, zwei Arten:
 * - **Ueber das Browserfenster** (der Normalfall): eine CSS-Klasse am Wirtselement, position:fixed. Nicht die
 *   Fullscreen-API des Browsers - die nimmt den Bildschirm, und Dialoge der Seite wie die Bild-Auswahl
 *   erschienen dann nicht.
 * - **An Ort und Stelle**, wenn ein Vorfahre position:fixed einfaengt (Dialog): der Editor bleibt im Fluss und
 *   bekommt die Mindestgroesse aus den Optionen (fullscreenMinWidth/-Height, CSS-Laengen wie 900px oder 80vw);
 *   die Breitenbegrenzung des Mud-Dialogs wird solange aufgehoben, damit er mitwachsen kann.
 *
 * Das DOM bleibt, wo Blazor es hingelegt hat. Escape oder der Knopf beenden ihn. Die Hoehe wird ueber den
 * Editor gesetzt (setHeight), weil er sie sonst fest behaelt.
 */
function setFullscreen(entry, on) {
    if (!entry || !entry.editor || entry.fullscreen === on) {
        return;
    }
    entry.fullscreen = on;
    const host = entry.host;
    if (on) {
        entry.inPlace = fixedContainingBlock(host) !== null;
        entry.normalHeightPx = host.getBoundingClientRect().height;
        if (entry.inPlace) {
            entry.savedMinWidth = host.style.minWidth;
            host.style.minWidth = entry.fullscreenMinWidth;
            const dialog = host.closest('.mud-dialog');
            if (dialog) {
                entry.unlockedDialog = { element: dialog, maxWidth: dialog.style.maxWidth };
                dialog.style.maxWidth = 'none';
            }
            host.classList.add('itv-markdown-fullscreen-inplace');
        } else {
            host.classList.add('itv-markdown-fullscreen');
            document.documentElement.classList.add('itv-markdown-fullscreen-open');
        }
    } else {
        host.classList.remove('itv-markdown-fullscreen', 'itv-markdown-fullscreen-inplace');
        document.documentElement.classList.remove('itv-markdown-fullscreen-open');
        if (entry.savedMinWidth !== undefined) {
            host.style.minWidth = entry.savedMinWidth;
            entry.savedMinWidth = undefined;
        }
        if (entry.unlockedDialog) {
            entry.unlockedDialog.element.style.maxWidth = entry.unlockedDialog.maxWidth;
            entry.unlockedDialog = null;
        }
    }
    if (on) {
        applyFullscreenHeight(entry);
        // Fenstergroesse aendert sich (Drehen, Groesse ziehen, vh-Angaben): Hoehe nachziehen.
        entry.onFullscreenResize = () => applyFullscreenHeight(entry);
        window.addEventListener('resize', entry.onFullscreenResize);
    } else {
        if (entry.onFullscreenResize) {
            window.removeEventListener('resize', entry.onFullscreenResize);
            entry.onFullscreenResize = null;
        }
        entry.editor.setHeight(entry.height);
    }
    if (entry.fullscreenButton) {
        entry.fullscreenButton.innerHTML = on ? FULLSCREEN_EXIT_ICON : FULLSCREEN_ICON;
        entry.fullscreenButton.setAttribute('aria-pressed', on ? 'true' : 'false');
    }
    if (on) {
        entry.onFullscreenKey = e => {
            if (e.key === 'Escape') {
                // Eine offene Groessen-Leiste schliesst zuerst; erst der naechste Escape beendet das Vollbild.
                if (openSizeBar) {
                    return;
                }
                e.preventDefault();
                setFullscreen(entry, false);
            }
        };
        document.addEventListener('keydown', entry.onFullscreenKey);
    } else if (entry.onFullscreenKey) {
        document.removeEventListener('keydown', entry.onFullscreenKey);
        entry.onFullscreenKey = null;
    }
    entry.editor.focus();
}

function buildFullscreenButton(entry, language) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'toastui-editor-toolbar-icons itv-md-fullscreen';
    button.setAttribute('aria-pressed', 'false');
    button.innerHTML = FULLSCREEN_ICON;
    button.addEventListener('click', () => setFullscreen(entry, !entry.fullscreen));
    entry.fullscreenButton = button;
    const german = (language || '').toLowerCase().startsWith('de');
    return { name: 'itvFullscreen', tooltip: german ? 'Vollbild (Esc beendet)' : 'Full screen (Esc to leave)', el: button };
}

/**
 * Baut den Editor in das Element mit der Id auf.
 * options: { value, height, initialEditType, language, dark, readOnly, allowUpload, schemes, resolveSchemes, pickers,
 *            assets: { css, darkCss, js, languageJs } }
 * Liefert true, wenn er steht. Scheitert es, WIRFT diese Funktion - der Grund landet damit ueber die
 * JSException auch im Server-Log und nicht nur in der Browser-Konsole. Die Komponente faengt das und
 * schaltet auf ein einfaches Textfeld um.
 */
export async function init(id, dotNetRef, options) {
    const opts = options || {};
    try {
        if (!opts.assets || !opts.assets.css || !opts.assets.js) {
            throw new Error('Markdown editor: the addresses of the editor files are missing '
                + '(options.assets.css/js).');
        }

        await ensureEditorLoaded(opts.assets);

        const host = document.getElementById(id);
        if (!host) {
            throw new Error(`Markdown editor: element ${id} not found.`);
        }

        destroy(id);

        const schemes = opts.schemes || null;
        const resolveSchemes = Array.isArray(opts.resolveSchemes) ? opts.resolveSchemes : [];
        const hasReferences = (schemes && Object.keys(schemes).length !== 0) || resolveSchemes.length !== 0;
        // Immer: die Bild-Darstellung (Groesse, Verweise) braucht ihn auch ohne Ablage.
        const imageContext = { schemes: schemes, resolveSchemes: resolveSchemes, cache: new Map(), pending: new Set(),
            dotNetRef: dotNetRef, root: host, readOnly: opts.readOnly === true };
        let timer = null;
        const entry = {};

        const push = () => {
            if (!entry.editor || !dotNetRef) {
                return;
            }
            try {
                dotNetRef.invokeMethodAsync('OnEditorChanged', entry.editor.getMarkdown());
            } catch (e) {
                // Kein Circuit mehr (Seite verlassen, Verbindung weg): der Text ist dann ohnehin
                // nicht mehr zu retten, aber stillschweigend verschwinden soll der Fehler nicht.
                console.warn('[ITV] Markdown editor could not report its text to Blazor:', e);
            }
        };

        const pickerItems = Array.isArray(opts.pickers) && opts.pickers.length !== 0
            ? buildPickerButtons(opts.pickers, async kind => {
                try {
                    const reference = await dotNetRef.invokeMethodAsync('PickResource', kind);
                    if (reference) {
                        applyReference(entry.editor, reference);
                        push();
                    }
                } catch (e) {
                    console.error('[ITV] Markdown editor: resource picker failed:', e);
                }
            })
            : [];

        const toolbar = (pickerItems.length !== 0 ? TOOLBAR.concat([pickerItems]) : TOOLBAR)
            .concat([[buildFullscreenButton(entry, opts.language)]]);
        entry.height = opts.height || '400px';
        entry.fullscreenMinWidth = opts.fullscreenMinWidth || '80vw';
        entry.fullscreenMinHeight = opts.fullscreenMinHeight || '75vh';

        const editor = new toastui.Editor({
            el: host,
            height: opts.height || '400px',
            initialEditType: opts.initialEditType || 'wysiwyg',
            previewStyle: 'vertical',
            usageStatistics: false,
            hideModeSwitch: false,
            language: opts.language || 'en-US',
            toolbarItems: toolbar,
            plugins: [referenceImagePlugin(imageContext)],
            initialValue: opts.value || '',
            hooks: {
                // Eingefuegte/gezogene Bilder. OHNE diesen Haken schriebe der Editor sie als data:-URI
                // in den Text - der landete in der Datenbank und in jeder Auslieferung. Hier gehen sie
                // stattdessen in die Ablage und kommen als Verweis zurueck, den die Ablage bestimmt
                // (`resource:name`, `file:Modul/Zweck/Id`).
                addImageBlobHook: (blob, callback) => {
                    if (!opts.allowUpload) {
                        console.warn('[ITV] Markdown editor: image paste rejected (no upload target).');
                        dotNetRef.invokeMethodAsync('OnUploadRejected').catch(() => { });
                        return false;
                    }

                    // Ueber eine JS-Stream-Referenz und NICHT als base64-Argument: eine
                    // Blazor-Server-Verbindung nimmt je Nachricht standardmaessig nur 32 KB an - ein
                    // eingefuegter Screenshot risse sie ab.
                    const streamRef = DotNet.createJSStreamReference(blob);
                    dotNetRef.invokeMethodAsync('UploadResource', blob.name || null, blob.type || null, streamRef)
                        .then(reference => {
                            if (reference && reference.url) {
                                callback(reference.url, reference.text || '');
                            }
                        })
                        .catch(e => console.error('[ITV] Markdown editor: upload failed:', e));
                    return false;   // false = der Editor fuegt nichts selbst ein; das macht callback.
                }
            }
        });

        editor.on('change', () => {
            // Gebuendelt: der Server soll den Zwischenstand kennen, aber nicht jeden Tastendruck.
            window.clearTimeout(timer);
            timer = window.setTimeout(push, DEBOUNCE_MS);
        });

        // Beim Verlassen sofort - sonst koennte ein Klick auf "Speichern" schneller sein als das
        // Buendel-Fenster und die zuletzt getippten Zeichen fehlten.
        editor.on('blur', () => {
            window.clearTimeout(timer);
            push();
        });

        entry.editor = editor;
        entry.host = host;
        entry.observer = hasReferences ? observeImages(host, imageContext) : null;
        editors[id] = entry;

        setDark(id, opts.dark === null || opts.dark === undefined ? detectDark() : opts.dark === true);

        if (opts.readOnly === true) {
            host.classList.add('itv-markdown-readonly');
        }

        return true;
    } catch (e) {
        // Beides: in der Konsole steht das echte Fehlerobjekt (mit Stack), weitergeworfen wird es
        // fuer das Server-Log.
        console.error('[ITV] Markdown editor could not be created:', e);
        throw e;
    }
}

/** Der aktuelle Text. Das ist der verlaessliche Weg zum Inhalt - nicht der zuletzt gemeldete. */
export function getMarkdown(id) {
    const entry = editors[id];
    return entry ? entry.editor.getMarkdown() : null;
}

/**
 * Setzt den Text von aussen (z.B. weil die Maske eine andere Sprache geladen hat).
 * Ist er derselbe, passiert nichts - sonst spraenge die Einfuegemarke bei jedem Rendern ans Ende.
 */
export function setMarkdown(id, value) {
    const entry = editors[id];
    if (!entry) {
        return;
    }
    const next = value || '';
    if (entry.editor.getMarkdown() !== next) {
        entry.editor.setMarkdown(next, false);
    }
}

/**
 * Schiebt ROHTEXT an die Einfuegemarke.
 *
 * **Achtung, das ist kein Markdown-Einfuegen.** `insertText` legt in beiden Modi einen Text-Knoten an;
 * im WYSIWYG-Modus bleibt eine Auszeichnung darin also Text und wird beim Speichern escaped. Fuer
 * Bilder und Verweise gibt es deshalb insertResource() - siehe die Notiz dort.
 *
 * Liefert den Text NACH dem Einfuegen zurueck, damit Blazor seinen Stand nachziehen kann, ohne auf die
 * gebuendelte Meldung zu warten.
 */
export function insert(id, markdown) {
    const entry = editors[id];
    if (!entry) {
        return null;
    }
    entry.editor.insertText(markdown || '');
    entry.editor.focus();
    return entry.editor.getMarkdown();
}

/**
 * Setzt einen Verweis ein - der Weg fuer InsertImageAsync/InsertLinkAsync der Komponente.
 * Liefert den Text NACH dem Einsetzen zurueck, damit Blazor seinen Stand nachziehen kann.
 */
export function insertResource(id, kind, url, text) {
    const entry = editors[id];
    if (!entry) {
        return null;
    }
    applyReference(entry.editor, { kind: kind, url: url, text: text });
    return entry.editor.getMarkdown();
}

/** Dunkles Thema an/aus. Die Farben liegen unter .toastui-editor-dark, beide CSS sind geladen. */
export function setDark(id, dark) {
    const entry = editors[id];
    if (!entry) {
        return;
    }
    entry.host.classList.toggle('toastui-editor-dark', dark === true);
}

export function destroy(id) {
    const entry = editors[id];
    if (!entry) {
        return;
    }
    try {
        if (entry.fullscreen) {
            // Sonst blieben Tastatur-Haken und die Sperre des Seiten-Scrollens zurueck.
            setFullscreen(entry, false);
        }
        if (entry.observer) {
            entry.observer.disconnect();
        }
        entry.editor.destroy();
    } catch (e) {
        // Aufraeumen darf nichts umwerfen - aber es soll nachvollziehbar bleiben, wenn es hakt.
        console.warn('[ITV] Markdown editor could not be disposed:', e);
    }
    delete editors[id];
}
