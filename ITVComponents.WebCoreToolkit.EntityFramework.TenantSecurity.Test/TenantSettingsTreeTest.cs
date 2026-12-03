using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using ITVComponents.EFRepo.Options;
using ITVComponents.WebCoreToolkit.Configuration;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.CoreIdentityTree;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.DependencyInjection;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Security.ComponentTrust;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Extensions;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.GlobalFiltering;
using ITVComponents.WebCoreToolkit.Security;
using ITVComponents.WebCoreToolkit.Security.ComponentTrust;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TreeModels = ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models;
using Vm = ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.VirtualModels;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test
{
    /// <summary>
    /// Mandanten-Einstellungen im Baum: ein Kind liest, was ein Vorfahre vererbbar hinterlegt hat - und nur das.
    /// </summary>
    /// <remarks>
    /// Der Provider holt sich je Lesevorgang einen frischen Kontext, und der startet mit
    /// <c>IncludeParentTree = false</c>. Dann liefert die Sicht "den Baum hinauf" nur die eigene Zeile und die
    /// Einstellungs-Tabelle nur die des eigenen Mandanten: jede geerbte Einstellung fehlte still. Diese Tests
    /// laufen deshalb MIT angemeldetem Benutzer und MIT dem echten Filter der Baum-Sicht - ohne beide waere der
    /// Mandantenfilter gar nicht scharf, jede Einstellung jedes Mandanten sichtbar, und der Test bewiese nichts
    /// (siehe <see cref="FilterOptions"/>).
    /// Der Kontext lebt, wie beim Konsumenten, in einer anderen Assembly als der Provider.
    /// <para>Baum: acme (Wurzel) &gt; acme-a &gt; acme-a1, daneben acme-b als Geschwister von acme-a.</para>
    /// </remarks>
    [TestClass]
    public class TenantSettingsTreeTest
    {
        private const string Root = "acme";
        private const string Child = "acme-a";
        private const string GrandChild = "acme-a1";
        private const string Sibling = "acme-b";
        private const string Key = "CustomerFieldsDefinition";

        private string dbName;

        [TestInitialize]
        public void Setup()
        {
            dbName = $"tenantSettingsTree_{Guid.NewGuid():N}";
            using var world = new World(dbName, Root);
            world.SeedTree();
        }

        // --- Lesen ------------------------------------------------------------------------------

        [TestMethod]
        public void AnInheritableSettingOfTheRoot_ReachesTheGrandChild()
        {
            Seed(Root, "root", inheritable: true);

            using var world = new World(dbName, GrandChild);
            Assert.AreEqual("root", world.Settings.GetJsonSetting(Key));
        }

        [TestMethod]
        public void ANonInheritableSettingOfTheRoot_StaysWithTheRoot()
        {
            Seed(Root, "root", inheritable: false);

            using (var child = new World(dbName, Child))
            {
                Assert.IsNull(child.Settings.GetJsonSetting(Key));
            }

            using var root = new World(dbName, Root);
            Assert.AreEqual("root", root.Settings.GetJsonSetting(Key), "for its own tenant the flag does not matter.");
        }

        [TestMethod]
        public void TheNearestSetting_Wins()
        {
            Seed(Root, "root", inheritable: true);
            Seed(Child, "child", inheritable: true);

            using var world = new World(dbName, GrandChild);
            Assert.AreEqual("child", world.Settings.GetJsonSetting(Key));
        }

        [TestMethod]
        public void ALiteralSetting_IsInheritedTheSameWay()
        {
            Seed(Root, "root-literal", inheritable: true, json: false);

            using var world = new World(dbName, GrandChild);
            Assert.AreEqual("root-literal", world.Settings.GetLiteralSetting(Key));
            Assert.IsNull(world.Settings.GetJsonSetting(Key), "json and literal settings are separate.");
        }

        [TestMethod]
        public void TheExplicitScopeOfTheCurrentTenant_ReadsItsChainUpwards()
        {
            Seed(Root, "root", inheritable: true);

            using var world = new World(dbName, Child);
            Assert.AreEqual("root", world.Settings.GetJsonSetting(Key, Child));
        }

        // --- Keine fremden Mandanten --------------------------------------------------------------

        [TestMethod]
        public void TheSettingOfASibling_IsNotVisible()
        {
            Seed(Sibling, "sibling", inheritable: true);

            using var world = new World(dbName, Child);
            Assert.IsNull(world.Settings.GetJsonSetting(Key));
            Assert.IsNull(world.Settings.GetJsonSetting(Key, Sibling),
                "an explicit scope naming another tenant must not open that tenant's settings.");
        }

        [TestMethod]
        public void TheSettingOfAChild_IsNotVisibleToItsParent()
        {
            Seed(Child, "child", inheritable: true);

            using var world = new World(dbName, Root);
            Assert.IsNull(world.Settings.GetJsonSetting(Key));
        }

        // --- Schreiben ------------------------------------------------------------------------------

        [TestMethod]
        public void AWrittenSetting_IsInheritableByDefault()
        {
            using (var root = new World(dbName, Root))
            {
                root.Settings.UpdateJsonSetting(Key, Root, "written");
            }

            using var grandChild = new World(dbName, GrandChild);
            Assert.AreEqual("written", grandChild.Settings.GetJsonSetting(Key));
        }

        [TestMethod]
        public void AWrittenSetting_MarkedNotInheritable_StaysWithItsTenant()
        {
            using (var root = new World(dbName, Root))
            {
                root.Settings.UpdateJsonSetting(Key, Root, "written", SettingInheritance.NotInheritable);
                Assert.AreEqual("written", root.Settings.GetJsonSetting(Key));
            }

            using var child = new World(dbName, Child);
            Assert.IsNull(child.Settings.GetJsonSetting(Key));
        }

        [TestMethod]
        public void UpdatingAnExistingSetting_KeepsItsFlag()
        {
            Seed(Root, "root", inheritable: true);

            using (var root = new World(dbName, Root))
            {
                // Only a NEW row takes the choice: an existing one may have been set in the administration.
                root.Settings.UpdateJsonSetting(Key, Root, "updated", SettingInheritance.NotInheritable);
            }

            using var child = new World(dbName, Child);
            Assert.AreEqual("updated", child.Settings.GetJsonSetting(Key));
        }

        // --- Testgeruest ----------------------------------------------------------------------------

        private void Seed(string tenantName, string value, bool inheritable, bool json = true)
        {
            using var world = new World(dbName, Root);
            using var ctx = world.Inspect();
            var tenantId = ctx.Tenants.IgnoreQueryFilters().Single(n => n.TenantName == tenantName).TenantId;
            ctx.TenantSettings.Add(new TreeModels.TreeModels.HierarchyTenantSetting
            {
                TenantId = tenantId, SettingsKey = Key, SettingsValue = value, JsonSetting = json,
                Inheritable = inheritable
            });
            ctx.SaveChanges();
        }

        private sealed class World : IDisposable
        {
            private readonly ServiceProvider services;
            private readonly IServiceScope scope;

            public World(string dbName, string currentTenant)
            {
                var options = new DbContextOptionsBuilder<SettingsTreeContext>()
                    .UseInMemoryDatabase(dbName).Options;

                var sc = new ServiceCollection();
                sc.AddSingleton<IPermissionScope>(new FixedScope(currentTenant));
                sc.AddSingleton<IContextUserProvider>(new SignedInUser());
                sc.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
                sc.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
                sc.AddSingleton(Microsoft.Extensions.Options.Options.Create(FilterOptions()));
                sc.AddSingleton(options);
                sc.AddSingleton<ISecurityAccessProvider, DbSecurityAccessProvider>();
                sc.AddSingleton<IToolkitContextFactory>(sp => new TestContextFactory(sp));
                // The real registration: it also proves the provider's dependencies resolve from the container.
                sc.UseTenantSettings<SettingsTreeContext>();
                services = sc.BuildServiceProvider();
                scope = services.CreateScope();
                Settings = scope.ServiceProvider.GetRequiredService<IScopedSettingsProvider>();
            }

            public IScopedSettingsProvider Settings { get; }

            /// <summary>Wurzel acme mit acme-a (darunter acme-a1) und acme-b.</summary>
            public void SeedTree()
            {
                using var ctx = Inspect();
                var root = Tenant(ctx, Root, null);
                var child = Tenant(ctx, Child, root.TenantId);
                Tenant(ctx, GrandChild, child.TenantId);
                Tenant(ctx, Sibling, root.TenantId);
            }

            private static TreeModels.HierarchyTenant Tenant(SettingsTreeContext ctx, string name, int? parentId)
            {
                var tenant = new TreeModels.HierarchyTenant
                {
                    TenantName = name, DisplayName = name, TenantNameLower = name, ParentTenantId = parentId
                };
                ctx.Tenants.Add(tenant);
                ctx.SaveChanges();
                return tenant;
            }

            /// <summary>Ein Kontext zum Vorbereiten und Nachsehen.</summary>
            public SettingsTreeContext Inspect() => ActivatorUtilities.CreateInstance<SettingsTreeContext>(services);

            public void Dispose()
            {
                scope.Dispose();
                services.Dispose();
            }
        }

        private sealed class TestContextFactory : IToolkitContextFactory
        {
            private readonly IServiceProvider services;

            public TestContextFactory(IServiceProvider services) => this.services = services;

            public T Create<T>() where T : class
                => (T)(object)ActivatorUtilities.CreateInstance<SettingsTreeContext>(services);

            public IContextLease<T> Lease<T>() where T : class
            {
                var ctx = ActivatorUtilities.CreateInstance<SettingsTreeContext>(services);
                return new ContextLease<T>((T)(object)ctx, ctx);
            }

            private sealed class ContextLease<T> : IContextLease<T> where T : class
            {
                private readonly IDisposable owner;

                public ContextLease(T context, IDisposable owner)
                {
                    Context = context;
                    this.owner = owner;
                }

                public T Context { get; }

                public void Dispose() => owner.Dispose();
            }
        }

        private sealed class FixedScope : PermissionScopeBase
        {
            private readonly string scope;

            public FixedScope(string scope) => this.scope = scope;

            protected override string GetPermissionScopePrefix() => scope;

            protected override void SetPermissionScopePrefix(string newScope, bool asTemporary)
                => throw new NotSupportedException();
        }

        /// <summary>Angemeldet - sonst ist der Mandantenfilter gar nicht aktiv und der Test bewiese nichts.</summary>
        private sealed class SignedInUser : IContextUserProvider
        {
            public ClaimsPrincipal User { get; } = new(new ClaimsIdentity(
                new[] { new Claim(System.Security.Claims.ClaimTypes.Name, "tester") }, "Test"));

            public IDictionary<string, object> RouteData { get; } = new Dictionary<string, object>();

            public string RequestPath => "/";

            public IServiceProvider Services => null;
        }

        /// <summary>
        /// Der globale Filter, um den es geht: der der Sicht "den Baum hinauf", unveraendert aus dem Toolkit.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Er ist es, der die Vererbung verhinderte: ohne <c>IncludeParentTree</c> laesst er nur die eigene Zeile
        /// (<c>ParentLevel == 1</c>) durch. Und er bindet die Sicht an den aktuellen Mandanten - daran haengt, dass
        /// Geschwister und Kinder unsichtbar bleiben, denn <c>GetJsonSetting(key)</c> schraenkt selbst nicht ein.
        /// </para>
        /// <para>
        /// Der Filter der Einstellungs-Tabelle (<c>CurrentTenantTree.Contains(TenantId)</c>) fehlt hier bewusst: der
        /// InMemory-Provider kann ihn nicht uebersetzen, seit <c>CurrentTenantTree</c> gepuffert als
        /// <c>EnumerableQuery</c> geliefert wird ("could not be translated" in der Navigationsexpansion). Er schraenkt
        /// ohnehin nur auf dieselbe Kette ein, die die Sicht schon liefert.
        /// </para>
        /// </remarks>
        private static DbContextModelBuilderOptions<SettingsTreeContext> FilterOptions()
        {
            var options = new DbContextModelBuilderOptions<SettingsTreeContext>();
            GlobalFilterBuilder.ConfigureTrees<SettingsTreeContext, string>(options);
            return options;
        }

        /// <summary>
        /// Ein eigener Kontext-Typ und nicht <c>ClientAppMachineAccessTreeTest.TreeTestContext</c>: EF puffert das
        /// Modell je Typ, und die Filter hier gehoeren nicht in jenes Modell - je nach Reihenfolge der Tests haette
        /// sonst die eine Klasse das Modell der anderen bekommen.
        /// </summary>
        public class SettingsTreeContext : AspNetTreeSecurityContext<SettingsTreeContext>
        {
            public SettingsTreeContext(IPermissionScope tenantProvider, IContextUserProvider userProvider,
                ISecurityAccessProvider securityAccessProvider, ILogger<SettingsTreeContext> logger,
                Microsoft.Extensions.Options.IOptions<DbContextModelBuilderOptions<SettingsTreeContext>> modelBuilderOptions,
                DbContextOptions<SettingsTreeContext> options)
                : base(tenantProvider, userProvider, securityAccessProvider, logger, modelBuilderOptions, options)
            {
            }

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                // Wie in ClientAppMachineAccessTreeTest.TreeTestContext: berechnete Spalten setzt der Test selbst,
                // schluessellose Sichten brauchen fuer InMemory HasNoKey, und die Sicht "den Baum hinauf" wird aus
                // der Mandantentabelle nachgebaut (bis drei Ebenen).
                modelBuilder.Entity<TreeModels.HierarchyTenant>()
                    .Property(t => t.TenantNameLower).ValueGeneratedNever();

                foreach (var keyless in modelBuilder.Model.GetEntityTypes()
                             .Where(n => n.FindPrimaryKey() == null).ToList())
                {
                    modelBuilder.Entity(keyless.ClrType).HasNoKey();
                }

                modelBuilder.Entity<Vm.UpwardsTenantView>().ToInMemoryQuery(() =>
                    Set<TreeModels.HierarchyTenant>().Select(t => new Vm.UpwardsTenantView
                        {
                            OutermostLeafTenantId = t.TenantId, OutermostLeafTenantName = t.TenantName,
                            ParentTenantId = t.TenantId, ParentTenantName = t.TenantName, ParentLevel = 1
                        })
                        .Concat(Set<TreeModels.HierarchyTenant>().Where(t => t.ParentTenantId != null)
                            .Select(t => new Vm.UpwardsTenantView
                            {
                                OutermostLeafTenantId = t.TenantId, OutermostLeafTenantName = t.TenantName,
                                ParentTenantId = t.ParentTenantId.Value, ParentTenantName = t.ParentTenant.TenantName,
                                ParentLevel = 2
                            }))
                        .Concat(Set<TreeModels.HierarchyTenant>()
                            .Where(t => t.ParentTenant != null && t.ParentTenant.ParentTenantId != null)
                            .Select(t => new Vm.UpwardsTenantView
                            {
                                OutermostLeafTenantId = t.TenantId, OutermostLeafTenantName = t.TenantName,
                                ParentTenantId = t.ParentTenant.ParentTenantId.Value,
                                ParentTenantName = t.ParentTenant.ParentTenant.TenantName, ParentLevel = 3
                            })));

                modelBuilder.Entity<TreeModels.TreeModels.HierarchyExternalOAuthService>()
                    .Property(s => s.CalculatedUniqueServiceName).ValueGeneratedNever();
            }
        }
    }
}
