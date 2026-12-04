using System;
using System.Linq;
using ITVComponents.WebCoreToolkit.Blazor.TenantSettings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.TenantSettings
{
    /// <summary>
    /// Registrierung der Einstellungs-Reiter: Reihenfolge, doppelte Keys, Abschaltliste, Schluesselregeln.
    /// </summary>
    [TestClass]
    public class SettingsModuleRegistryTest
    {
        private readonly TestLogs logs = new();

        private ISettingsModuleRegistry Build(Action<IServiceCollection> setup)
        {
            var services = new ServiceCollection();
            services.AddLogging(b => b.AddProvider(logs));
            setup(services);
            return services.BuildServiceProvider().GetRequiredService<ISettingsModuleRegistry>();
        }

        private bool Logged(LogLevel level, string part)
            => logs.Entries.Any(e => e.Level == level && e.Message.Contains(part, StringComparison.Ordinal));

        [TestMethod]
        public void Modules_AreOrderedByOrderThenKey()
        {
            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => { m.Key = "z.last"; m.Order = 10; })
                .RegisterSettingsModule<SectionA>(m => { m.Key = "b.second"; m.Order = 5; })
                .RegisterSettingsModule<SectionB>(m => { m.Key = "a.first"; m.Order = 5; }));

            CollectionAssert.AreEqual(new[] { "a.first", "b.second", "z.last" }, registry.Modules.Select(m => m.Key).ToArray());
        }

        [TestMethod]
        public void DuplicateKey_FirstWins_AndIsLoggedAsError()
        {
            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => m.Key = "same")
                .RegisterSettingsModule<SectionB>(m => m.Key = "SAME"));

            Assert.AreEqual(1, registry.Modules.Count);
            Assert.AreEqual(typeof(SectionA), registry.Modules[0].ComponentType);
            Assert.IsTrue(Logged(LogLevel.Error, "registered twice"));
        }

        [TestMethod]
        public void SameComponentUnderTheSameKey_FromTwoPaths_IsOneSection_WithoutError()
        {
            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => { m.Key = "payments.ownaccess"; m.Title = "first"; })
                .RegisterSettingsModule<SectionA>(m => { m.Key = "Payments.OwnAccess"; m.Title = "second"; }));

            Assert.AreEqual(1, registry.Modules.Count);
            Assert.AreEqual("first", registry.Modules[0].Title);
            Assert.IsFalse(Logged(LogLevel.Error, "registered twice"));
        }

        [TestMethod]
        public void DisabledModules_HideByKeyAndByPrefixPattern()
        {
            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => m.Key = "payments.account")
                .RegisterSettingsModule<SectionA>(m => m.Key = "payments.terminals")
                .RegisterSettingsModule<SectionA>(m => m.Key = "paymentsx.other")
                .RegisterSettingsModule<SectionA>(m => m.Key = "tenant.address")
                .ConfigureTenantSettings(o => o.DisabledModules.Add("payments.*"))
                .DisableSettingsModule("Tenant.Address"));

            CollectionAssert.AreEqual(new[] { "paymentsx.other" }, registry.Modules.Select(m => m.Key).ToArray(),
                "The pattern covers keys below the prefix only, not keys merely starting with the same letters.");
            Assert.IsNull(registry.Find("payments.account"));
            Assert.IsTrue(registry.IsRegistered("payments.account"), "Disabled is still registered: its own route keeps working.");
            Assert.IsFalse(Logged(LogLevel.Warning, "matches no registered"));
        }

        [TestMethod]
        public void OptInModule_IsOff_UntilEnabled()
        {
            var off = Build(s => s
                .RegisterSettingsModule<SectionA>(m => m.Key = "tenant.address")
                .RegisterSettingsModule<SectionB>(m => { m.Key = "account.mytenants"; m.OptIn = true; }));

            CollectionAssert.AreEqual(new[] { "tenant.address" }, off.Modules.Select(m => m.Key).ToArray());
            Assert.IsNull(off.Find("account.mytenants"));
            Assert.IsTrue(off.IsRegistered("account.mytenants"));

            var on = Build(s => s
                .RegisterSettingsModule<SectionA>(m => m.Key = "tenant.address")
                .RegisterSettingsModule<SectionB>(m => { m.Key = "account.mytenants"; m.OptIn = true; })
                .EnableSettingsModule("Account.MyTenants"));

            CollectionAssert.AreEqual(new[] { "account.mytenants", "tenant.address" }, on.Modules.Select(m => m.Key).ToArray());
            Assert.IsFalse(Logged(LogLevel.Warning, "matches no opt-in"));
        }

        [TestMethod]
        public void OptInModule_EnabledByPattern_DisabledStillWins()
        {
            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => { m.Key = "account.mytenants"; m.OptIn = true; })
                .RegisterSettingsModule<SectionB>(m => { m.Key = "account.other"; m.OptIn = true; })
                .ConfigureTenantSettings(o => o.EnabledModules.Add("account.*"))
                .DisableSettingsModule("account.other"));

            CollectionAssert.AreEqual(new[] { "account.mytenants" }, registry.Modules.Select(m => m.Key).ToArray());
        }

        [TestMethod]
        public void EnabledEntry_MatchingNoOptInModule_IsWarned()
        {
            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => m.Key = "tenant.address")
                .EnableSettingsModule("tenant.address"));

            Assert.AreEqual(1, registry.Modules.Count, "Enabling a section that is on anyway changes nothing.");
            Assert.IsTrue(Logged(LogLevel.Warning, "'tenant.address' matches no opt-in settings module"));
        }

        [TestMethod]
        public void ConfiguredOrder_WinsOverTheRegisteredOne_OthersKeepTheirs()
        {
            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => { m.Key = "tenant.address"; m.Order = 100; })
                .RegisterSettingsModule<SectionA>(m => { m.Key = "billing.subscription"; m.Order = 400; })
                .RegisterSettingsModule<SectionB>(m => { m.Key = "store.receipt"; m.Order = 800; })
                .OrderSettingsModule("Store.Receipt", 50)
                .ConfigureTenantSettings(o => o.ModuleOrder["billing.subscription"] = 100));

            CollectionAssert.AreEqual(new[] { "store.receipt", "billing.subscription", "tenant.address" },
                registry.Modules.Select(m => m.Key).ToArray(),
                "Configured values replace the registered ones; equal values are ordered by key.");
            Assert.AreEqual(800, registry.Find("store.receipt")!.Order, "The registration itself is not changed.");
            Assert.IsFalse(Logged(LogLevel.Warning, "ModuleOrder"));
        }

        [TestMethod]
        public void ConfiguredOrder_BindsFromTheWebPartSection_WithDottedKeys()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new System.Collections.Generic.Dictionary<string, string?>
                {
                    ["TenantSettings:ModuleOrder:store.receipt"] = "50",
                    ["TenantSettings:ModuleOrder:TENANT.ADDRESS"] = "900"
                })
                .Build();
            var options = new TenantSettingsOptions();
            config.GetSection("TenantSettings").Bind(options);

            var registry = Build(s => s
                .RegisterSettingsModule<SectionA>(m => { m.Key = "tenant.address"; m.Order = 100; })
                .RegisterSettingsModule<SectionB>(m => { m.Key = "store.receipt"; m.Order = 800; })
                .ConfigureTenantSettings(o =>
                {
                    foreach (var entry in options.ModuleOrder)
                    {
                        o.ModuleOrder[entry.Key] = entry.Value;
                    }
                }));

            CollectionAssert.AreEqual(new[] { "store.receipt", "tenant.address" }, registry.Modules.Select(m => m.Key).ToArray());
        }

        [TestMethod]
        public void OrderEntry_MatchingNothing_IsWarned()
        {
            Build(s => s
                .RegisterSettingsModule<SectionA>(m => m.Key = "tenant.address")
                .OrderSettingsModule("tenant.adress", 5));

            Assert.IsTrue(Logged(LogLevel.Warning, "ModuleOrder entry 'tenant.adress' matches no registered settings module"));
        }

        [TestMethod]
        public void DisabledEntry_MatchingNothing_IsWarned()
        {
            Build(s => s
                .RegisterSettingsModule<SectionA>(m => m.Key = "tenant.address")
                .DisableSettingsModule("tenant.adress"));

            Assert.IsTrue(Logged(LogLevel.Warning, "'tenant.adress' matches no registered settings module"));
        }

        [TestMethod]
        public void Find_IgnoresCase_AndKnowsUnknownKeys()
        {
            var registry = Build(s => s.RegisterSettingsModule<SectionA>(m => m.Key = "tenant.address"));

            Assert.IsNotNull(registry.Find("Tenant.Address"));
            Assert.IsNull(registry.Find("tenant.unknown"));
            Assert.IsFalse(registry.IsRegistered("tenant.unknown"));
        }

        [TestMethod]
        public void Activate_AddsUp_AcrossSeveralCalls()
        {
            var registry = Build(s => s
                .ConfigureTenantSettings(o => o.Activate = true)
                .ConfigureTenantSettings(o => o.Activate |= false));

            Assert.IsTrue(registry.IsActive);
        }

        [TestMethod]
        public void WithoutConfiguration_ThePageIsInactive()
            => Assert.IsFalse(Build(s => s.RegisterSettingsModule<SectionA>(m => m.Key = "a")).IsActive);

        [TestMethod]
        [DataRow("")]
        [DataRow("with space")]
        [DataRow("slash/key")]
        [DataRow("ends.")]
        [DataRow("umlaut.ä")]
        public void InvalidKey_IsRejectedAtRegistration(string key)
            => Assert.ThrowsExactly<ArgumentException>(() =>
                new ServiceCollection().RegisterSettingsModule<SectionA>(m => m.Key = key));

        [TestMethod]
        public void StartCheck_IsRegisteredOnce()
        {
            var services = new ServiceCollection()
                .RegisterSettingsModule<SectionA>(m => m.Key = "a")
                .RegisterSettingsModule<SectionB>(m => m.Key = "b")
                .DisableSettingsModule("a");

            Assert.AreEqual(1, services.Count(d => d.ServiceType == typeof(IHostedService)));
            Assert.AreEqual(1, services.Count(d => d.ServiceType == typeof(ISettingsModuleRegistry)));
        }
    }
}
