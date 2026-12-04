using System.Linq;
using Bunit;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.TenantSettings
{
    /// <summary>
    /// Die alte Route eines Reiters leitet nur um, wenn die Seite aktiv, der Reiter eingeschaltet und fuer den
    /// Benutzer sichtbar ist; sonst zeigt sie den Reiter wie bisher.
    /// </summary>
    [TestClass]
    public class SettingsModuleRedirectTest : BunitContext
    {
        private const string OldPage = "http://localhost/Account/Manage/Subscription?session=42";

        private readonly TestLogs logs = new();
        private readonly FakeSettingsAccess access = new();

        [TestInitialize]
        public void Arrange()
        {
            Services.AddLogging(b => b.AddProvider(logs));
            Services.AddSingleton<ISettingsModuleAccess>(access);
        }

        private NavigationManager Nav => Services.GetRequiredService<NavigationManager>();

        private IRenderedComponent<SettingsModuleRedirect> RenderOldPage(string key)
        {
            Nav.NavigateTo(OldPage);
            return Render<SettingsModuleRedirect>(p => p
                .Add(x => x.Key, key)
                .AddChildContent("<p class=\"standalone\">old page</p>"));
        }

        private void Subscription(bool active)
            => Services
                .RegisterSettingsModule<SectionA>(m => m.Key = "billing.subscription")
                .ConfigureTenantSettings(o => o.Activate = active);

        [TestMethod]
        public void ActiveVisibleSection_Redirects_AndKeepsTheQuery()
        {
            Subscription(active: true);
            var cut = RenderOldPage("billing.subscription");

            Assert.AreEqual("http://localhost/TenantSettings/billing.subscription?session=42", Nav.Uri);
            Assert.AreEqual(0, cut.FindAll(".standalone").Count);
        }

        [TestMethod]
        public void InactivePage_ShowsTheOldPage()
        {
            Subscription(active: false);
            var cut = RenderOldPage("billing.subscription");

            Assert.AreEqual(OldPage, Nav.Uri);
            Assert.AreEqual(1, cut.FindAll(".standalone").Count);
        }

        [TestMethod]
        public void NoRegistryAtAll_ShowsTheOldPage()
        {
            var cut = RenderOldPage("billing.subscription");

            Assert.AreEqual(OldPage, Nav.Uri);
            Assert.AreEqual(1, cut.FindAll(".standalone").Count);
        }

        [TestMethod]
        public void DisabledSection_ShowsTheOldPage()
        {
            Subscription(active: true);
            Services.DisableSettingsModule("billing.*");
            var cut = RenderOldPage("billing.subscription");

            Assert.AreEqual(OldPage, Nav.Uri);
            Assert.AreEqual(1, cut.FindAll(".standalone").Count);
        }

        [TestMethod]
        public void SectionTheUserMayNotSee_ShowsTheOldPage()
        {
            Subscription(active: true);
            access.Hidden.Add("billing.subscription");
            var cut = RenderOldPage("billing.subscription");

            Assert.AreEqual(OldPage, Nav.Uri);
            Assert.AreEqual(1, cut.FindAll(".standalone").Count);
        }

        [TestMethod]
        public void UnregisteredKey_ShowsTheOldPage_AndIsWarned()
        {
            Subscription(active: true);
            var cut = RenderOldPage("billing.subscriptoin");

            Assert.AreEqual(1, cut.FindAll(".standalone").Count);
            Assert.IsTrue(logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("'billing.subscriptoin'")));
        }
    }
}
