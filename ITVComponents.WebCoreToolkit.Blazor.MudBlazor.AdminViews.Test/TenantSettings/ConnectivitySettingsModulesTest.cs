using System;
using System.Linq;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Components.ClientApps;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Components.ExternalServices;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Components.SharedAssets;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TsvExt = ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.Extensions.DependencyInjectionExtensions;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.TenantSettings
{
    /// <summary>
    /// Freigaben, Client-Anwendungen, Geraete-Kopplung und Zugangsdaten externer Dienste als Reiter der Mandanten-Einstellungen.
    /// </summary>
    [TestClass]
    public class ConnectivitySettingsModulesTest
    {
        private static (ISettingsModuleRegistry Registry, IServiceProvider Provider) Build()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddLocalization(o => o.ResourcesPath = "Resources");
            TsvExt.RegisterShareSettings(services);
            TsvExt.RegisterClientAppSettings(services);
            TsvExt.RegisterExternalServiceSettings(services);
            var provider = services.BuildServiceProvider();
            return (provider.GetRequiredService<ISettingsModuleRegistry>(), provider);
        }

        [TestMethod]
        public void Sections_AreRegisteredInOrder_WithTheirComponents()
        {
            var registry = Build().Registry;

            CollectionAssert.AreEqual(new[] { "sharing.shares", "connectivity.clientapps", "connectivity.devicepairing", "connectivity.credentials" },
                registry.Modules.Select(m => m.Key).ToArray());
            Assert.AreEqual(typeof(SharedAssetsSettings), registry.Find("sharing.shares")!.ComponentType);
            Assert.AreEqual(typeof(ClientAppsSettings), registry.Find("connectivity.clientapps")!.ComponentType);
            Assert.AreEqual(typeof(DevicePairingSettings), registry.Find("connectivity.devicepairing")!.ComponentType);
            Assert.AreEqual(typeof(ExternalServiceCredentialsSettings), registry.Find("connectivity.credentials")!.ComponentType);
        }

        [TestMethod]
        public void Sections_CarryThePagesRightsAndFeatures()
        {
            var registry = Build().Registry;

            Assert.IsNull(registry.Find("sharing.shares")!.RequiredPermissions, "Shares are per user, like the page.");
            Assert.AreEqual("Apps.View,Apps.Write", registry.Find("connectivity.clientapps")!.RequiredPermissions);
            Assert.AreEqual("Apps.Pairing.Confirm", registry.Find("connectivity.devicepairing")!.RequiredPermissions);
            Assert.AreEqual("ITVCustomerViews,ITVAdminViews", registry.Find("connectivity.devicepairing")!.RequiredFeatures);
            Assert.AreEqual("Services.Connections.ManageCredentials,Services.Connections.Write", registry.Find("connectivity.credentials")!.RequiredPermissions);
            Assert.AreEqual("ITVCustomerViews,ITVAdminViews", registry.Find("connectivity.credentials")!.RequiredFeatures);
        }

        [TestMethod]
        public void Titles_ExistInTheResource()
        {
            var (registry, provider) = Build();
            var factory = provider.GetRequiredService<IStringLocalizerFactory>();

            foreach (var module in registry.Modules)
            {
                Assert.IsFalse(factory.Create(module.TitleResource!)[module.TitleKey!].ResourceNotFound,
                    $"{module.Key}: title '{module.TitleKey}' missing");
            }
        }
    }
}
