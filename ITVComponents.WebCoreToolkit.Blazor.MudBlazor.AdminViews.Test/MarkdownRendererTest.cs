using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.HelpViews.Rendering;
using ITVComponents.WebCoreToolkit.Blazor.SharedComponents;
using ITVComponents.Security;
using ITVComponents.WebCoreToolkit.Routing;
using ITVComponents.WebCoreToolkit.ServiceShared.Options;
using ITVComponents.WebCoreToolkit.ServiceShared.Service;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test
{
    /// <summary>
    /// Der gemeinsame Markdown-Renderer (Leitfaden &#167;143, Issue MiniStore-Markdown-PickerAndViewer). Was er
    /// ausgibt, landet ueber MarkupString im DOM - auch bei anonymen Lesern und bei Text, den nicht nur
    /// Administratoren schreiben (Kundennotizen, Beschreibungen in der Online-Buchung).
    /// </summary>
    [TestClass]
    public class MarkdownRendererTest
    {
        private static readonly MarkdownRenderer Renderer = new();

        [TestMethod]
        public void RawHtmlStaysText()
        {
            var html = Renderer.ToHtml("Hallo <script>alert(1)</script> <img src=x onerror=alert(1)>");
            Assert.IsFalse(html.Contains("<script", StringComparison.OrdinalIgnoreCase), html);
            Assert.IsFalse(html.Contains("<img", StringComparison.OrdinalIgnoreCase), html);
        }

        [TestMethod]
        [DataRow("[klick](javascript:alert(1))")]
        [DataRow("[klick](JavaScript:alert(1))")]
        [DataRow("[klick](java&#9;script:alert(1))")]
        [DataRow("[klick](vbscript:msgbox(1))")]
        [DataRow("[klick](data:text/html;base64,PHNjcmlwdD4=)")]
        [DataRow("<javascript:alert(1)>")]
        [DataRow("[klick][r]\n\n[r]: javascript:alert(1)")]
        public void DangerousLinkAddressesBecomeText(string markdown)
        {
            var html = Renderer.ToHtml(markdown);
            Assert.IsFalse(html.Contains("href", StringComparison.OrdinalIgnoreCase), html);
        }

        [TestMethod]
        public void GenericAttributesAreNotAvailable()
        {
            var html = Renderer.ToHtml("[klick](https://example.org){onclick=\"alert(1)\"}");
            // Escaped text is fine ("{onclick=&quot;...}"); it must not become an attribute of a tag.
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(html, "<[^>]*onclick", System.Text.RegularExpressions.RegexOptions.IgnoreCase), html);
        }

        [TestMethod]
        public void DangerousImageSourcesBecomeAltText()
        {
            var html = Renderer.ToHtml("![Bild](javascript:alert(1)) ![Daten](data:image/png;base64,AAAA)");
            Assert.IsFalse(html.Contains("<img", StringComparison.OrdinalIgnoreCase), html);
            StringAssert.Contains(html, "Bild");
            StringAssert.Contains(html, "Daten");
        }

        [TestMethod]
        public void SafeAddressesPass_ExternalLinksOpenInANewTab()
        {
            var html = Renderer.ToHtml("[a](https://example.org) [b](/orders/1) [c](mailto:a@example.org) ![d](/img/d.png)");
            StringAssert.Contains(html, "href=\"https://example.org\"");
            StringAssert.Contains(html, "target=\"_blank\"");
            StringAssert.Contains(html, "rel=\"noopener noreferrer\"");
            StringAssert.Contains(html, "href=\"/orders/1\"");
            StringAssert.Contains(html, "href=\"mailto:a@example.org\"");
            StringAssert.Contains(html, "src=\"/img/d.png\"");
            Assert.AreEqual(1, Count(html, "target=\"_blank\""), "only the external link: " + html);
        }

        [TestMethod]
        public void ExternalImagesCanBeSwitchedOff()
        {
            var options = new MarkdownRenderOptions { AllowExternalImages = false };
            var html = Renderer.ToHtml("![fremd](https://tracker.example.org/p.gif) ![eigen](/img/e.png)", options);
            Assert.IsFalse(html.Contains("tracker.example.org"), html);
            StringAssert.Contains(html, "src=\"/img/e.png\"");
        }

        [TestMethod]
        public void MediaEmbedsOnlyOnRequest()
        {
            const string markdown = "![Video](https://www.youtube.com/watch?v=dQw4w9WgXcQ)";
            Assert.IsFalse(Renderer.ToHtml(markdown).Contains("<iframe"), "no third-party embeds by default");
            var withEmbeds = Renderer.ToHtml(markdown, new MarkdownRenderOptions { Features = MarkdownFeatures.Default | MarkdownFeatures.MediaEmbeds });
            StringAssert.Contains(withEmbeds, "<iframe");
        }

        [TestMethod]
        public async Task ReferencesGoToTheResolver_UnresolvedOnesStayText()
        {
            var options = new MarkdownRenderOptions { ReferenceSchemes = new[] { FileHandlerMarkdownResourcePicker.Scheme } };
            var asked = new List<string>();
            var html = await Renderer.ToHtmlAsync(
                "![Foto](file:CustomerImages/CustomerImage/a.png) ![Weg](file:CustomerImages/CustomerImage/gone.png) ![Foto](file:CustomerImages/CustomerImage/a.png)",
                options,
                reference =>
                {
                    asked.Add(reference);
                    return Task.FromResult(reference.EndsWith("a.png") ? "/t/File/c.TOKEN" : null);
                });

            StringAssert.Contains(html, "src=\"/t/File/c.TOKEN\"");
            Assert.IsFalse(html.Contains("file:"), html);
            StringAssert.Contains(html, "Weg");
            Assert.AreEqual(2, asked.Count, "each reference once");
        }

        [TestMethod]
        public void AResolverCannotSmuggleADangerousAddress()
        {
            var options = new MarkdownRenderOptions { ReferenceSchemes = new[] { "x:" } };
            var html = Renderer.ToHtml("[a](x:1)", options, _ => "javascript:alert(1)");
            Assert.IsFalse(html.Contains("href"), html);
        }

        [TestMethod]
        public void FileReferencesRoundTrip()
        {
            var reference = FileHandlerMarkdownResourcePicker.FormatReference("CustomerImages", "CustomerImage", "42/foto 1.png");
            Assert.AreEqual("file:CustomerImages/CustomerImage/42%2Ffoto%201.png", reference);
            Assert.IsTrue(FileHandlerMarkdownResourcePicker.TryParseReference(reference, out var module, out var reason, out var id));
            Assert.AreEqual("CustomerImages", module);
            Assert.AreEqual("CustomerImage", reason);
            Assert.AreEqual("42/foto 1.png", id);
            Assert.IsFalse(FileHandlerMarkdownResourcePicker.TryParseReference("file:OnlyModule", out _, out _, out _));
            Assert.IsFalse(FileHandlerMarkdownResourcePicker.TryParseReference("resource:x", out _, out _, out _));
        }

        [TestMethod]
        public void PrefixResolutionMatchesTheEditorScript()
        {
            var prefixes = new Dictionary<string, string> { ["resource:"] = "/t/help/res/" };
            Assert.AreEqual("/t/help/res/mein%20bild", MarkdownResourceUrls.ResolveByPrefix("resource: /mein bild", prefixes));
            Assert.IsNull(MarkdownResourceUrls.ResolveByPrefix("resource:", prefixes));
            Assert.IsNull(MarkdownResourceUrls.ResolveByPrefix("file:x/y/z", prefixes));
        }

        #region image size (#size=25|50|75)

        [TestMethod]
        public void ImageSizeBecomesAClass_NotPartOfTheAddress()
        {
            var html = Renderer.ToHtml("![a](/img/a.png#size=50) ![b](/img/b.png)");
            StringAssert.Contains(html, "src=\"/img/a.png\"");
            StringAssert.Contains(html, "class=\"itv-md-img-50\"");
            Assert.IsFalse(html.Contains("size="), html);
            Assert.AreEqual(1, Count(html, "itv-md-img-"), "only the sized image: " + html);
        }

        [TestMethod]
        public void UnknownSizesAreLeftAlone()
        {
            var html = Renderer.ToHtml("![a](/img/a.png#size=33)");
            StringAssert.Contains(html, "src=\"/img/a.png#size=33\"");
            Assert.IsFalse(html.Contains("itv-md-img-"), html);
        }

        [TestMethod]
        public async Task SizedReferencesAreResolvedWithoutTheSize()
        {
            var options = new MarkdownRenderOptions { ReferenceSchemes = new[] { FileHandlerMarkdownResourcePicker.Scheme } };
            var asked = new List<string>();
            var html = await Renderer.ToHtmlAsync("![Foto](file:M/R/a.png#size=25)", options, reference =>
            {
                asked.Add(reference);
                return Task.FromResult<string?>("/t/File/c.TOKEN");
            });

            CollectionAssert.AreEqual(new[] { "file:M/R/a.png" }, asked);
            StringAssert.Contains(html, "src=\"/t/File/c.TOKEN\"");
            StringAssert.Contains(html, "class=\"itv-md-img-25\"");
        }

        [TestMethod]
        public void LinksKeepTheirFragment()
        {
            var html = Renderer.ToHtml("[a](/page#size=50)");
            StringAssert.Contains(html, "href=\"/page#size=50\"");
        }

        [TestMethod]
        public void SizeSuffixRoundTrip()
        {
            Assert.AreEqual("file:M/R/a.png#size=75", MarkdownImageSize.WithSize("file:M/R/a.png#size=25", 75));
            Assert.AreEqual("file:M/R/a.png", MarkdownImageSize.WithSize("file:M/R/a.png#size=25", null));
            Assert.AreEqual("file:M/R/a.png", MarkdownImageSize.Split("file:M/R/a.png#size=50", out var size));
            Assert.AreEqual(50, size);
        }

        #endregion

        #region file links follow the host's route form

        /// <summary>Jeder Aufruf am Datei-Dienst ist hier ein Testfehler: die Aufloesung baut nur das Token.</summary>
        public class NoFileService : DispatchProxy
        {
            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
                => throw new NotSupportedException($"{targetMethod?.Name} is not expected here.");
        }

        private sealed class NobodySignedIn : AuthenticationStateProvider
        {
            public override Task<AuthenticationState> GetAuthenticationStateAsync()
                => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
        }

        private static FileHandlerMarkdownResourcePicker Picker(bool? hostTokenAsQuery, bool? pickerTokenAsQuery = null)
        {
            // Nur fuer CompressToken; greift einmal je Prozess.
            PasswordSecurity.InitializeAes("markdown-renderer-test");
            var services = new ServiceCollection();
            services.AddSingleton(DispatchProxy.Create<IFileServiceHandler, NoFileService>());
            services.AddSingleton<AuthenticationStateProvider, NobodySignedIn>();
            services.AddSingleton<IUrlFormat, TenantUrls>();
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            if (hostTokenAsQuery is { } asQuery)
            {
                services.Configure<FileLinkOptions>(o => o.FileTokenAsQuery = asQuery);
            }

            return new FileHandlerMarkdownResourcePicker(services.BuildServiceProvider(), "CustomerImages", "CustomerImage")
            {
                TokenAsQuery = pickerTokenAsQuery
            };
        }

        [TestMethod]
        [DataRow(true, null, "/t/File?FileToken=c.", DisplayName = "host: query")]
        [DataRow(false, null, "/t/File/c.", DisplayName = "host: path")]
        [DataRow(null, null, "/t/File/c.", DisplayName = "no Net part: path")]
        [DataRow(false, true, "/t/File?FileToken=c.", DisplayName = "explicit on the picker wins")]
        public async Task FileLinksUseTheRouteFormOfTheHost(bool? host, bool? picker, string expectedStart)
        {
            var url = await Picker(host, picker).ResolveUrlAsync(FileHandlerMarkdownResourcePicker.FormatReference("CustomerImages", "CustomerImage", "a.png"));
            Assert.IsNotNull(url);
            Assert.IsTrue(url.StartsWith(expectedStart, StringComparison.Ordinal), url);
        }

        #endregion

        #region help renderer on top

        private sealed class TenantUrls : IUrlFormat
        {
            public string FormatUrl(string url) => url.Replace("[SlashPermissionScope]", "/t");
        }

        [TestMethod]
        public void HelpKeepsItsSchemes()
        {
            var help = new HelpContentRenderer(new TenantUrls());

            var signedIn = help.ToHtml("![Logo](resource:logo) [Kunden](module:Customers)", "de", userAuthenticated: true);
            StringAssert.Contains(signedIn, "src=\"/t/help/res/logo?c=de\"");
            StringAssert.Contains(signedIn, "href=\"/t/Customers\"");

            var anonymous = help.ToHtml("[Kunden](module:Customers)", "de", userAuthenticated: false);
            Assert.IsFalse(anonymous.Contains("href"), anonymous);
            StringAssert.Contains(anonymous, "<span class=\"itv-help-module-link\">Kunden</span>");
        }

        [TestMethod]
        public void HelpNoLongerPassesScriptLinks()
        {
            var html = new HelpContentRenderer(new TenantUrls()).ToHtml("[x](javascript:alert(1))", null, true);
            Assert.IsFalse(html.Contains("href"), html);
        }

        #endregion

        private static int Count(string text, string part)
        {
            var count = 0;
            for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }
    }
}
