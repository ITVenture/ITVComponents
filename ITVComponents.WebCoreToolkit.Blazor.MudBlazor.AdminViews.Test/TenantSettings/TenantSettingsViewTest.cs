using System;
using System.Globalization;
using System.Linq;
using Bunit;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSettingsViews.Components;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MudBlazor.Services;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.TenantSettings
{
    /// <summary>
    /// Die Einstellungsseite: welche Reiter erscheinen, welcher offen ist, was ein kaputter Reiter anrichtet.
    /// </summary>
    [TestClass]
    public class TenantSettingsViewTest : BunitContext
    {
        private readonly TestLogs logs = new();
        private readonly FakeSettingsAccess access = new();
        private CultureInfo? previousCulture;

        [TestInitialize]
        public void Arrange()
        {
            // Die Texte werden auf Englisch (neutrale resx) geprueft, egal in welcher Sprache die Maschine laeuft.
            previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            JSInterop.Mode = JSRuntimeMode.Loose;
            Services.AddMudServices();
            Services.AddLogging(b => b.AddProvider(logs));
            Services.AddLocalization(o => o.ResourcesPath = "Resources");
            Services.AddSingleton<ISettingsModuleAccess>(access);
        }

        [TestCleanup]
        public void Restore() => CultureInfo.CurrentUICulture = previousCulture!;

        private void TwoSections(bool active = true)
            => Services
                .RegisterSettingsModule<SectionA>(m => { m.Key = "a"; m.Title = "Alpha"; m.Order = 1; })
                .RegisterSettingsModule<SectionB>(m => { m.Key = "b"; m.Title = "Beta"; m.Order = 2; })
                .ConfigureTenantSettings(o => o.Activate = active);

        private IRenderedComponent<TenantSettingsView> RenderView(string? section = null)
            => Render<TenantSettingsView>(p => p.Add(x => x.Section, section));

        private string[] TabTitles(IRenderedComponent<TenantSettingsView> cut)
            => cut.FindAll(".mud-tab").Select(t => t.TextContent.Trim()).ToArray();

        [TestMethod]
        public void Inactive_ShowsTheNotice_AndNoSection()
        {
            TwoSections(active: false);
            var cut = RenderView();

            StringAssert.Contains(cut.Markup, "The settings page is not activated.");
            Assert.AreEqual(0, cut.FindAll(".section-a").Count);
            Assert.IsTrue(logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("not activated")));
        }

        [TestMethod]
        public void NoSectionRegisteredAtAll_ShowsTheNotice()
        {
            var cut = RenderView();
            StringAssert.Contains(cut.Markup, "The settings page is not activated.", "Without any registration there is no registry.");
        }

        [TestMethod]
        public void Sections_AppearInOrder_AndTheFirstIsOpen()
        {
            TwoSections();
            var cut = RenderView();

            CollectionAssert.AreEqual(new[] { "Alpha", "Beta" }, TabTitles(cut));
            Assert.AreEqual("A:a", cut.Find(".section-a").TextContent, "The open section gets its key through the context.");
            Assert.AreEqual(0, cut.FindAll(".section-b").Count, "Only the open section is built.");
        }

        [TestMethod]
        public void Section_SitsInItsOwnFullWidthElement_InsideTheFillingContainer()
        {
            TwoSections();
            var cut = RenderView();

            Assert.AreEqual(1, cut.FindAll("div.itv-tenant-settings").Count);
            Assert.AreEqual(1, cut.FindAll(".mud-tabs.itv-tenant-settings-tabs").Count,
                "Only the page's own tabs carry the class the layout rules start from (§139).");
            var section = cut.Find(".itv-tenant-settings-section");
            Assert.IsNotNull(section.QuerySelector(".section-a"), "The tab content is wrapped, whatever its root elements.");
        }

        [TestMethod]
        public void SectionTheUserMayNotSee_IsLeftOut()
        {
            TwoSections();
            access.Hidden.Add("a");
            var cut = RenderView("a");

            CollectionAssert.AreEqual(new[] { "Beta" }, TabTitles(cut));
            Assert.AreEqual("B:b", cut.Find(".section-b").TextContent, "A hidden deep link opens the first visible section.");
        }

        [TestMethod]
        public void NothingVisible_ShowsTheNotice()
        {
            TwoSections();
            access.Hidden.UnionWith(new[] { "a", "b" });

            StringAssert.Contains(RenderView().Markup, "There are no settings available for you here.");
        }

        [TestMethod]
        public void DisabledSection_IsLeftOut()
        {
            TwoSections();
            Services.DisableSettingsModule("b");

            CollectionAssert.AreEqual(new[] { "Alpha" }, TabTitles(RenderView()));
        }

        [TestMethod]
        public void DeepLink_OpensTheNamedSection_IgnoringCase()
        {
            TwoSections();
            var cut = RenderView("B");

            Assert.AreEqual("B:b", cut.Find(".section-b").TextContent);
            Assert.AreEqual(0, cut.FindAll(".section-a").Count);
        }

        [TestMethod]
        public void UnknownDeepLink_OpensTheFirstSection()
        {
            TwoSections();
            Assert.AreEqual(1, RenderView("nope").FindAll(".section-a").Count);
        }

        [TestMethod]
        public void ChoosingATab_ReplacesTheAddressWithItsDeepLink()
        {
            TwoSections();
            var cut = RenderView();

            cut.FindAll(".mud-tab")[1].Click();

            var nav = Services.GetRequiredService<NavigationManager>();
            Assert.AreEqual("http://localhost/TenantSettings/b", nav.Uri);
        }

        [TestMethod]
        public void BrokenSection_ShowsAnErrorNotice_AndIsLogged()
        {
            Services
                .RegisterSettingsModule<BrokenSection>(m => { m.Key = "broken"; m.Title = "Broken"; })
                .ConfigureTenantSettings(o => o.Activate = true);

            var cut = RenderView();

            StringAssert.Contains(cut.Markup, "This section could not be displayed.");
            CollectionAssert.AreEqual(new[] { "Broken" }, TabTitles(cut), "The page itself survives.");
            Assert.IsTrue(logs.Entries.Any(e => e.Level == LogLevel.Error && e.Message.Contains("'broken' failed to render")));
        }

        [TestMethod]
        public void Title_ComesFromTheResource_AndFallsBackToThePlainTitle()
        {
            Services
                .RegisterSettingsModule<SectionA>(m =>
                {
                    m.Key = "a"; m.Order = 1;
                    m.TitleResource = typeof(TenantSettingsMessages); m.TitleKey = "TenantSettings_PageTitle";
                })
                .RegisterSettingsModule<SectionB>(m =>
                {
                    m.Key = "b"; m.Order = 2; m.Title = "Plain";
                    m.TitleResource = typeof(TenantSettingsMessages); m.TitleKey = "Missing_Key";
                })
                .ConfigureTenantSettings(o => o.Activate = true);

            CollectionAssert.AreEqual(new[] { "Settings", "Plain" }, TabTitles(RenderView()));
            Assert.IsTrue(logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("'Missing_Key'")));
        }
    }
}
