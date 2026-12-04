using System;
using System.Linq;
using ITVComponents.WebCoreToolkit.BillingViews.Blazor;
using ITVComponents.WebCoreToolkit.BillingViews.Blazor.Components.Payments;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using BillingExt = ITVComponents.WebCoreToolkit.BillingViews.Blazor.Extensions.DependencyInjectionExtensions;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.BillingViews.Test
{
    /// <summary>
    /// Abo und Zahlungen als Reiter der Mandanten-Einstellungen: welche Ansichten welche Reiter mitbringen.
    /// </summary>
    [TestClass]
    public class BillingSettingsModulesTests
    {
        private static (ISettingsModuleRegistry Registry, IServiceProvider Provider) Build(Action<IServiceCollection> register)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddLocalization(o => o.ResourcesPath = "Resources");
            register(services);
            var provider = services.BuildServiceProvider();
            return (provider.GetRequiredService<ISettingsModuleRegistry>(), provider);
        }

        private static string[] Keys(ISettingsModuleRegistry registry) => registry.Modules.Select(m => m.Key).ToArray();

        [TestMethod]
        public void BillingViews_BringTheSubscription()
            => CollectionAssert.AreEqual(new[] { "billing.subscription" }, Keys(Build(BillingExt.RegisterSubscriptionSettings).Registry));

        [TestMethod]
        public void PaymentViews_BringAccountAndOwnAccess()
            => CollectionAssert.AreEqual(new[] { "payments.account", "payments.ownaccess" }, Keys(Build(BillingExt.RegisterPaymentSettings).Registry));

        [TestMethod]
        public void PaymentAndTerminalViews_ShareOneOwnAccessSection()
        {
            var registry = Build(s =>
            {
                BillingExt.RegisterPaymentSettings(s);
                BillingExt.RegisterTerminalSettings(s);
            }).Registry;

            CollectionAssert.AreEqual(new[] { "payments.account", "payments.ownaccess", "payments.terminals" }, Keys(registry));
            Assert.AreEqual(typeof(OwnAccessSettings), registry.Find("payments.ownaccess")!.ComponentType);
        }

        [TestMethod]
        public void PaymentSections_NeedTheFeatureAndThePagesRights()
        {
            var module = Build(BillingExt.RegisterTerminalSettings).Registry.Find("payments.terminals")!;

            Assert.AreEqual("TenantPayments", module.RequiredFeatures);
            Assert.AreEqual("TenantPayments.View,TenantPayments.Manage,TenantAdmin,Sysadmin", module.RequiredPermissions);
        }

        [TestMethod]
        public void Titles_ExistInTheResource()
        {
            var (registry, provider) = Build(s =>
            {
                BillingExt.RegisterSubscriptionSettings(s);
                BillingExt.RegisterPaymentSettings(s);
                BillingExt.RegisterTerminalSettings(s);
            });
            var factory = provider.GetRequiredService<IStringLocalizerFactory>();

            foreach (var module in registry.Modules)
            {
                Assert.IsFalse(factory.Create(module.TitleResource!)[module.TitleKey!].ResourceNotFound,
                    $"{module.Key}: title '{module.TitleKey}' missing");
            }
        }
    }
}
