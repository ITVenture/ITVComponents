using System;
using ITVComponents.WebCoreToolkit.Blazor.SharedComponents;
using ITVComponents.WebCoreToolkit.EntityFramework.HelpSystem;
using ITVComponents.WebCoreToolkit.Routing;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.HelpViews.Rendering
{
    /// <summary>Renders help Markdown to HTML, rewriting <c>resource:</c> media embeds and <c>module:</c> links.</summary>
    public interface IHelpContentRenderer
    {
        /// <summary>
        /// Renders <paramref name="markdown"/> to HTML. <c>resource:{name}</c> / <c>/resource/{name}</c> embeds
        /// are rewritten to the anonymous resource endpoint (pinned to <paramref name="culture"/>).
        /// <c>module:{path}</c> links become a real tenant-scoped link only when <paramref name="userAuthenticated"/>
        /// is true — otherwise just the (styled) link title is emitted (no navigation for anonymous readers).
        /// </summary>
        string ToHtml(string? markdown, string? culture, bool userAuthenticated);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Builds on the shared <see cref="IMarkdownRenderer"/> of the base (Leitfaden &#167;143): raw HTML off, link and
    /// image addresses restricted to safe schemes, no generic attributes. Only the help schemes are added here.
    /// Media embeds (YouTube/Vimeo/video files) stay on for help content - it is written by administrators.
    /// </remarks>
    public class HelpContentRenderer : IHelpContentRenderer
    {
        private const string ModuleScheme = "module:";

        private static readonly MarkdownRenderOptions Options = new()
        {
            Features = MarkdownFeatures.Default | MarkdownFeatures.MediaEmbeds,
            ReferenceSchemes = new[] { "resource:", "/resource/", ModuleScheme },
            // Anonymous readers get the title text, not a link (they can't reach the module anyway).
            UnlinkedClass = "itv-help-module-link",
            ExternalLinksInNewTab = false
        };

        private readonly IUrlFormat urlFormat;
        private readonly IMarkdownRenderer renderer;

        public HelpContentRenderer(IUrlFormat urlFormat, IMarkdownRenderer? renderer = null)
        {
            this.urlFormat = urlFormat;
            this.renderer = renderer ?? MarkdownRenderer.Shared;
        }

        public string ToHtml(string? markdown, string? culture, bool userAuthenticated)
            => renderer.ToHtml(markdown, Options, reference => Resolve(reference, culture, userAuthenticated));

        private string? Resolve(string url, string? culture, bool authenticated)
        {
            if (url.StartsWith(ModuleScheme, StringComparison.OrdinalIgnoreCase))
            {
                if (!authenticated)
                {
                    return null;
                }

                var path = url.Substring(ModuleScheme.Length).Trim();
                if (path.Length != 0 && !path.StartsWith("/"))
                {
                    path = "/" + path;
                }

                // Prefix with the current tenant (path-segment mode) or nothing (cookie mode) — the canonical
                // toolkit URL formatter resolves [SlashPermissionScope] to /{tenant} or "" accordingly.
                return urlFormat.FormatUrl("[SlashPermissionScope]" + path);
            }

            // Same tenant-scoping as module: links — the resource endpoint is reached under the current tenant path
            // segment (/{tenant}/help/res/...), so embedded media resolves against the tenant the reader is on.
            return TryResourceName(url, out var name)
                ? urlFormat.FormatUrl("[SlashPermissionScope]" + HelpRoutes.ResourceUrl(name, culture))
                : null;
        }

        private static bool TryResourceName(string url, out string name)
        {
            name = string.Empty;
            string raw;
            if (url.StartsWith("resource:", StringComparison.OrdinalIgnoreCase))
            {
                raw = url.Substring("resource:".Length);
            }
            else if (url.StartsWith("/resource/", StringComparison.OrdinalIgnoreCase))
            {
                raw = url.Substring("/resource/".Length);
            }
            else
            {
                return false;
            }

            raw = raw.Trim().TrimStart('/');
            var query = raw.IndexOf('?');
            if (query >= 0)
            {
                raw = raw.Substring(0, query);
            }

            if (raw.Length == 0)
            {
                return false;
            }

            name = raw;
            return true;
        }
    }
}
