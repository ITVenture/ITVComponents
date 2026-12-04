using System.Linq;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Components.Admin;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Components.Onboarding;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Handlers;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Localization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OnboardingExt = ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.OnboardingViews.Extensions.DependencyInjectionExtensions;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.TenantSettings
{
    /// <summary>
    /// Die Reiter der Mandanten-Administration in den Mandanten-Einstellungen: Keys, Reihenfolge, Rechte, Titel.
    /// </summary>
    [TestClass]
    public class OnboardingSettingsModulesTest
    {
        private static ISettingsModuleRegistry Registry(bool hierarchy)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            OnboardingExt.RegisterTenantSettingsModules(services, hierarchy);
            return services.BuildServiceProvider().GetRequiredService<ISettingsModuleRegistry>();
        }

        [TestMethod]
        public void Flat_RegistersTheTenantTabs_WithoutSubTenants()
            => CollectionAssert.AreEqual(
                new[] { "tenant.address", "tenant.locale", "tenant.users", "tenant.rolemappings", "tenant.consents" },
                Registry(hierarchy: false).Modules.Select(m => m.Key).ToArray());

        [TestMethod]
        public void Hierarchy_AddsTheSubTenants_BeforeTheConsents()
            => CollectionAssert.AreEqual(
                new[] { "tenant.address", "tenant.locale", "tenant.users", "tenant.rolemappings", "tenant.subtenants", "tenant.consents" },
                Registry(hierarchy: true).Modules.Select(m => m.Key).ToArray());

        [TestMethod]
        public void Tabs_CarryTheirPermissionsAndComponents()
        {
            var registry = Registry(hierarchy: true);

            Assert.AreEqual(typeof(TenantAddressSettings), registry.Find("tenant.address")!.ComponentType);
            Assert.AreEqual(typeof(TenantLocaleSettings), registry.Find("tenant.locale")!.ComponentType);
            Assert.AreEqual("Onboarding.Admin.BillingProfile.View,Onboarding.Admin.BillingProfile.Write",
                registry.Find("tenant.locale")!.RequiredPermissions,
                "Language and time zone keep the rights they had as part of the billing profile.");
            Assert.AreEqual(OnboardingAdminPermissions.ConsentsView, registry.Find("tenant.consents")!.RequiredPermissions);
            StringAssert.Contains(registry.Find("tenant.rolemappings")!.RequiredPermissions, OnboardingAdminPermissions.RoleMappingsDelegationAssign);
        }

        [TestMethod]
        public void MyTenants_IsAnOptInTab_WithoutPermissions()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            OnboardingExt.RegisterMyTenantsSettings(services);
            OnboardingExt.RegisterTenantSettingsModules(services, hierarchy: true);
            var off = services.BuildServiceProvider().GetRequiredService<ISettingsModuleRegistry>();
            Assert.IsNull(off.Find("account.mytenants"), "Off unless the host enables it.");
            Assert.IsTrue(off.IsRegistered("account.mytenants"));

            services.EnableSettingsModule("account.mytenants");
            var on = services.BuildServiceProvider().GetRequiredService<ISettingsModuleRegistry>();
            var tab = on.Find("account.mytenants")!;
            Assert.AreEqual(typeof(MyTenantsSettings), tab.ComponentType);
            Assert.IsTrue(string.IsNullOrEmpty(tab.RequiredPermissions), "It lists the user's own tenants only, like its page.");
            Assert.IsTrue(tab.OptIn);
            CollectionAssert.AreEqual(
                new[] { "tenant.address", "tenant.locale", "tenant.users", "tenant.rolemappings", "tenant.subtenants", "account.mytenants", "tenant.consents" },
                on.Modules.Select(m => m.Key).ToArray());
        }

        [TestMethod]
        public void Titles_ExistInTheResource()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddLocalization(o => o.ResourcesPath = "Resources");
            OnboardingExt.RegisterTenantSettingsModules(services, hierarchy: true);
            OnboardingExt.RegisterMyTenantsSettings(services);
            services.EnableSettingsModule("account.mytenants");
            var provider = services.BuildServiceProvider();
            var factory = provider.GetRequiredService<IStringLocalizerFactory>();

            foreach (var module in provider.GetRequiredService<ISettingsModuleRegistry>().Modules)
            {
                var text = factory.Create(module.TitleResource!)[module.TitleKey!];
                Assert.IsFalse(text.ResourceNotFound, $"{module.Key}: title '{module.TitleKey}' missing");
            }
        }
    }
}
