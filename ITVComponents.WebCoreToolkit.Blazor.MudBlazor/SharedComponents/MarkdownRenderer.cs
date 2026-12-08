using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>Die Markdig-Erweiterungen, die ein <see cref="IMarkdownRenderer"/> einschaltet.</summary>
    /// <remarks>
    /// Was hier FEHLT, fehlt mit Absicht: <c>GenericAttributes</c> (<c>{onclick=...}</c> setzte beliebige
    /// HTML-Attribute) gibt es nicht. <see cref="MediaEmbeds"/> bettet YouTube/Vimeo als <c>iframe</c> und Dateien als
    /// <c>video</c>/<c>audio</c> ein - fremde Inhalte, deshalb nicht in <see cref="Default"/>.
    /// </remarks>
    [Flags]
    public enum MarkdownFeatures
    {
        None = 0,
        PipeTables = 1 << 0,
        GridTables = 1 << 1,
        TaskLists = 1 << 2,
        AutoLinks = 1 << 3,
        Footnotes = 1 << 4,
        EmphasisExtras = 1 << 5,
        DefinitionLists = 1 << 6,
        Abbreviations = 1 << 7,
        Citations = 1 << 8,
        CustomContainers = 1 << 9,
        Figures = 1 << 10,
        Footers = 1 << 11,
        ListExtras = 1 << 12,
        Mathematics = 1 << 13,
        Diagrams = 1 << 14,
        AutoIdentifiers = 1 << 15,
        MediaEmbeds = 1 << 16,

        /// <summary>Alles ausser <see cref="MediaEmbeds"/> - entspricht den "Advanced Extensions" ohne Attribute und Einbettungen.</summary>
        Default = PipeTables | GridTables | TaskLists | AutoLinks | Footnotes | EmphasisExtras | DefinitionLists
                  | Abbreviations | Citations | CustomContainers | Figures | Footers | ListExtras | Mathematics
                  | Diagrams | AutoIdentifiers
    }

    /// <summary>Wie ein Markdown-Text angezeigt wird.</summary>
    public sealed class MarkdownRenderOptions
    {
        /// <summary>Die eingeschalteten Erweiterungen.</summary>
        public MarkdownFeatures Features { get; init; } = MarkdownFeatures.Default;

        /// <summary>Bilder einbetten. Aus: statt des Bildes steht sein Alt-Text.</summary>
        public bool AllowImages { get; init; } = true;

        /// <summary>
        /// Bilder von fremden Adressen (<c>http(s)://…</c>, <c>//…</c>) einbetten. Aus: nur relative Adressen und
        /// aufgeloeste Verweise der Ablage; fremde Bilder erscheinen als Alt-Text (kein Nachladen von fremden Servern).
        /// </summary>
        public bool AllowExternalImages { get; init; } = true;

        /// <summary>Verweise anklickbar machen. Aus: es bleibt der Text.</summary>
        public bool AllowLinks { get; init; } = true;

        /// <summary>Fremde Verweise in neuem Fenster, mit <c>rel="noopener noreferrer"</c>.</summary>
        public bool ExternalLinksInNewTab { get; init; } = true;

        /// <summary>
        /// Praefixe, deren Adressen der Aufloeser bekommt (<c>resource:</c>, <c>file:</c>, <c>module:</c>). Was er
        /// nicht aufloest, erscheint als Text bzw. Alt-Text.
        /// </summary>
        public IReadOnlyCollection<string> ReferenceSchemes { get; init; } = Array.Empty<string>();

        /// <summary>CSS-Klasse des <c>span</c>, das einen nicht anklickbaren Verweis traegt.</summary>
        public string UnlinkedClass { get; init; } = "itv-markdown-unlinked";
    }

    /// <summary>
    /// Wandelt Markdown in HTML, das gefahrlos ueber <c>MarkupString</c> ausgegeben werden kann.
    /// </summary>
    /// <remarks>
    /// <para>**Die Sicherheitsregeln sind nicht abschaltbar.** Rohes HTML ist aus. Adressen von Verweisen duerfen
    /// relativ sein oder <c>http</c>, <c>https</c>, <c>mailto</c>, <c>tel</c>; Bilder relativ, <c>http</c> oder
    /// <c>https</c>. Alles andere (<c>javascript:</c>, <c>data:</c>, <c>vbscript:</c> …) erscheint als Text -
    /// Markdig selbst prueft Adressen nicht, und <c>DisableHtml()</c> allein laesst <c>[x](javascript:…)</c> durch.
    /// Steuerzeichen und Leerraum in der Adresse zaehlen dabei nicht: der Browser ueberliest sie auch.</para>
    /// <para>Verweise mit einem der <see cref="MarkdownRenderOptions.ReferenceSchemes"/> gehen an den Aufloeser (die
    /// Ablage); das Ergebnis durchlaeuft dieselbe Pruefung.</para>
    /// </remarks>
    public interface IMarkdownRenderer
    {
        /// <summary>Rendert mit einem Aufloeser, der sofort antwortet (oder ohne).</summary>
        string ToHtml(string? markdown, MarkdownRenderOptions? options = null, Func<string, string?>? resolveReference = null);

        /// <summary>Rendert mit einem Aufloeser, der nachfragen muss (etwa eine Ablage, die ein Token erzeugt).</summary>
        Task<string> ToHtmlAsync(string? markdown, MarkdownRenderOptions? options, Func<string, Task<string?>>? resolveReference,
            CancellationToken cancellationToken = default);
    }

    /// <inheritdoc />
    public class MarkdownRenderer : IMarkdownRenderer
    {
        private static readonly MarkdownRenderOptions DefaultOptions = new();

        private static readonly ConcurrentDictionary<MarkdownFeatures, MarkdownPipeline> Pipelines = new();

        /// <summary>Eine gemeinsame Instanz fuer Aufrufer ohne DI - der Renderer haelt keinen Zustand.</summary>
        public static MarkdownRenderer Shared { get; } = new();

        /// <inheritdoc />
        public string ToHtml(string? markdown, MarkdownRenderOptions? options = null, Func<string, string?>? resolveReference = null)
        {
            if (string.IsNullOrWhiteSpace(markdown))
            {
                return string.Empty;
            }

            options ??= DefaultOptions;
            var document = Markdown.Parse(markdown, PipelineFor(options.Features));
            var resolved = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var reference in References(document, options))
            {
                resolved[reference] = resolveReference?.Invoke(reference);
            }

            return Render(document, options, resolved);
        }

        /// <inheritdoc />
        public async Task<string> ToHtmlAsync(string? markdown, MarkdownRenderOptions? options, Func<string, Task<string?>>? resolveReference,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(markdown))
            {
                return string.Empty;
            }

            options ??= DefaultOptions;
            var document = Markdown.Parse(markdown, PipelineFor(options.Features));
            var resolved = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var reference in References(document, options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                resolved[reference] = resolveReference is null ? null : await resolveReference(reference);
            }

            return Render(document, options, resolved);
        }

        /// <summary>Die Pipeline fuer eine Auswahl von Erweiterungen; rohes HTML ist immer aus.</summary>
        public static MarkdownPipeline PipelineFor(MarkdownFeatures features)
            => Pipelines.GetOrAdd(features, f =>
            {
                var builder = new MarkdownPipelineBuilder();
                if (f.HasFlag(MarkdownFeatures.Abbreviations)) builder.UseAbbreviations();
                if (f.HasFlag(MarkdownFeatures.AutoIdentifiers)) builder.UseAutoIdentifiers();
                if (f.HasFlag(MarkdownFeatures.Citations)) builder.UseCitations();
                if (f.HasFlag(MarkdownFeatures.CustomContainers)) builder.UseCustomContainers();
                if (f.HasFlag(MarkdownFeatures.DefinitionLists)) builder.UseDefinitionLists();
                if (f.HasFlag(MarkdownFeatures.EmphasisExtras)) builder.UseEmphasisExtras();
                if (f.HasFlag(MarkdownFeatures.Figures)) builder.UseFigures();
                if (f.HasFlag(MarkdownFeatures.Footers)) builder.UseFooters();
                if (f.HasFlag(MarkdownFeatures.Footnotes)) builder.UseFootnotes();
                if (f.HasFlag(MarkdownFeatures.GridTables)) builder.UseGridTables();
                if (f.HasFlag(MarkdownFeatures.Mathematics)) builder.UseMathematics();
                if (f.HasFlag(MarkdownFeatures.MediaEmbeds)) builder.UseMediaLinks();
                if (f.HasFlag(MarkdownFeatures.PipeTables)) builder.UsePipeTables();
                if (f.HasFlag(MarkdownFeatures.ListExtras)) builder.UseListExtras();
                if (f.HasFlag(MarkdownFeatures.TaskLists)) builder.UseTaskLists();
                if (f.HasFlag(MarkdownFeatures.Diagrams)) builder.UseDiagrams();
                if (f.HasFlag(MarkdownFeatures.AutoLinks)) builder.UseAutoLinks();
                return builder.DisableHtml().Build();
            });

        private static IEnumerable<string> References(MarkdownDocument document, MarkdownRenderOptions options)
            => options.ReferenceSchemes.Count == 0
                ? Enumerable.Empty<string>()
                : document.Descendants<LinkInline>()
                    .Select(l => l.IsImage ? MarkdownImageSize.Split(l.Url, out _) : l.Url)
                    .Where(u => !string.IsNullOrEmpty(u) && IsReference(u!, options))
                    .Distinct(StringComparer.Ordinal)
                    .ToList()!;

        internal static bool IsReference(string url, MarkdownRenderOptions options)
            => options.ReferenceSchemes.Any(s => url.StartsWith(s, StringComparison.OrdinalIgnoreCase));

        private static string Render(MarkdownDocument document, MarkdownRenderOptions options, IReadOnlyDictionary<string, string?> resolved)
        {
            using var writer = new StringWriter();
            var renderer = new HtmlRenderer(writer);
            PipelineFor(options.Features).Setup(renderer);

            // Erweiterungen wie MediaLinks haengen sich als TryWriter an den VORHANDENEN Link-Renderer. Ein blosses
            // Ersetzen verloere sie - die Einbettungen der Hilfe fielen so frueher still weg.
            var safeLinks = new SafeLinkRenderer(options, resolved);
            var original = renderer.ObjectRenderers.FindExact<LinkInlineRenderer>();
            if (original is not null)
            {
                foreach (var tryWriter in original.TryWriters)
                {
                    safeLinks.TryWriters.Add(tryWriter);
                }
            }

            renderer.ObjectRenderers.Replace<LinkInlineRenderer>(safeLinks);
            renderer.ObjectRenderers.Replace<AutolinkInlineRenderer>(new SafeAutolinkRenderer(options));
            renderer.Render(document);
            writer.Flush();
            return writer.ToString();
        }

        /// <summary>
        /// Ob eine Adresse als Verweis (<paramref name="forImage"/> false) bzw. als Bildquelle ausgegeben werden darf.
        /// </summary>
        public static bool IsSafeUrl(string? url, bool forImage)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            // Wie der Browser: Leerraum und Steuerzeichen zaehlen nicht ("java&#9;script:" ist javascript:).
            var probe = new string(url.Where(c => c > ' ' && c != '\u007f').ToArray());
            var colon = probe.IndexOf(':');
            var boundary = probe.IndexOfAny(new[] { '/', '?', '#' });
            if (colon < 0 || (boundary >= 0 && boundary < colon))
            {
                return true; // relativ
            }

            var scheme = probe.Substring(0, colon).ToLowerInvariant();
            return forImage
                ? scheme is "http" or "https"
                : scheme is "http" or "https" or "mailto" or "tel";
        }

        /// <summary>Ob die Adresse auf einen anderen Server zeigt (<c>http(s)://…</c> oder <c>//…</c>).</summary>
        public static bool IsExternalUrl(string url)
        {
            var probe = new string(url.Where(c => c > ' ').ToArray()).ToLowerInvariant();
            return probe.StartsWith("//") || probe.StartsWith("http:") || probe.StartsWith("https:");
        }

        private static void WriteUnlinked(HtmlRenderer renderer, string cssClass, Inline link)
        {
            renderer.Write("<span class=\"").WriteEscape(cssClass).Write("\">");
            if (link is ContainerInline container)
            {
                renderer.WriteChildren(container);
            }

            renderer.Write("</span>");
        }

        private sealed class SafeLinkRenderer : LinkInlineRenderer
        {
            private readonly MarkdownRenderOptions options;
            private readonly IReadOnlyDictionary<string, string?> resolved;

            public SafeLinkRenderer(MarkdownRenderOptions options, IReadOnlyDictionary<string, string?> resolved)
            {
                this.options = options;
                this.resolved = resolved;
            }

            protected override void Write(HtmlRenderer renderer, LinkInline link)
            {
                var url = link.Url ?? string.Empty;
                int? size = null;
                if (link.IsImage)
                {
                    url = MarkdownImageSize.Split(url, out size);
                }

                var isReference = IsReference(url, options);
                var target = isReference
                    ? resolved.TryGetValue(url, out var r) ? r : null
                    : url;
                if (target is not null && !IsSafeUrl(target, link.IsImage))
                {
                    target = null;
                }

                if (link.IsImage)
                {
                    if (!options.AllowImages || target is null || (!isReference && !options.AllowExternalImages && IsExternalUrl(target)))
                    {
                        WriteUnlinked(renderer, "itv-markdown-image-alt", link);
                        return;
                    }

                    link.Url = target;
                    if (size is { } percent)
                    {
                        link.GetAttributes().AddClass(MarkdownImageSize.CssClass(percent));
                    }

                    base.Write(renderer, link);
                    return;
                }

                if (!options.AllowLinks || target is null)
                {
                    WriteUnlinked(renderer, options.UnlinkedClass, link);
                    return;
                }

                link.Url = target;
                if (options.ExternalLinksInNewTab && IsExternalUrl(target))
                {
                    var attributes = link.GetAttributes();
                    attributes.AddPropertyIfNotExist("target", "_blank");
                    attributes.AddPropertyIfNotExist("rel", "noopener noreferrer");
                }

                base.Write(renderer, link);
            }
        }

        private sealed class SafeAutolinkRenderer : AutolinkInlineRenderer
        {
            private readonly MarkdownRenderOptions options;

            public SafeAutolinkRenderer(MarkdownRenderOptions options)
            {
                this.options = options;
            }

            protected override void Write(HtmlRenderer renderer, AutolinkInline link)
            {
                // <javascript:...> ist nach CommonMark ein gueltiger Autolink - als Text ausgeben.
                if (!options.AllowLinks || (!link.IsEmail && !IsSafeUrl(link.Url, false)))
                {
                    renderer.Write("<span class=\"").WriteEscape(options.UnlinkedClass).Write("\">")
                        .WriteEscape(link.Url).Write("</span>");
                    return;
                }

                if (!link.IsEmail && options.ExternalLinksInNewTab && IsExternalUrl(link.Url))
                {
                    var attributes = link.GetAttributes();
                    attributes.AddPropertyIfNotExist("target", "_blank");
                    attributes.AddPropertyIfNotExist("rel", "noopener noreferrer");
                }

                base.Write(renderer, link);
            }
        }
    }
    /// <summary>
    /// Die Groesse eines Bildes im Markdown-Text (Leitfaden &#167;146): ein Anhang <c>#size=25|50|75</c> an der Adresse,
    /// Prozent der Feldbreite. Ohne Anhang erscheint das Bild in Originalgroesse (hoechstens feldbreit).
    /// </summary>
    /// <remarks>
    /// Feste Stufen statt Pixel: sie passen sich der Breite an, und die Anzeige setzt nur eine bekannte CSS-Klasse
    /// (<c>itv-md-img-50</c>), nie ein <c>style</c> aus dem Text. Dieselbe Regel steht in <c>markdown-editor.js</c>.
    /// </remarks>
    public static class MarkdownImageSize
    {
        /// <summary>Die erlaubten Stufen in Prozent.</summary>
        public static readonly IReadOnlyList<int> Sizes = new[] { 25, 50, 75 };

        private const string Marker = "#size=";

        /// <summary>Trennt den Groessen-Anhang ab; liefert die Adresse ohne ihn.</summary>
        public static string Split(string? url, out int? size)
        {
            size = null;
            if (string.IsNullOrEmpty(url))
            {
                return url ?? string.Empty;
            }

            var at = url.LastIndexOf(Marker, StringComparison.OrdinalIgnoreCase);
            if (at < 0 || !int.TryParse(url.AsSpan(at + Marker.Length), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var value) || !Sizes.Contains(value))
            {
                return url;
            }

            size = value;
            return url.Substring(0, at);
        }

        /// <summary>Haengt die Groesse an (<c>null</c> = Originalgroesse, entfernt den Anhang).</summary>
        public static string WithSize(string url, int? size)
        {
            var bare = Split(url, out _);
            return size is { } value && Sizes.Contains(value) ? bare + Marker + value.ToString(System.Globalization.CultureInfo.InvariantCulture) : bare;
        }

        /// <summary>Die CSS-Klasse der Stufe.</summary>
        public static string CssClass(int size) => "itv-md-img-" + size.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
