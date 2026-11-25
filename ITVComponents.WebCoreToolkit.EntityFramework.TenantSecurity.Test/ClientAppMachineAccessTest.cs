using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using ITVComponents.EFRepo.Options;
using ITVComponents.WebCoreToolkit;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ITVComponents.Security;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.ExternalOAuthServices;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.FlatTenantModels;
using ITVComponents.WebCoreToolkit.Models.ExternalServiceConnect;
using Sec = ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Basic.Models;
using Tenant = ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.Tenant;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Test
{
    /// <summary>
    /// Nagelt fest, dass ein Client-App-Zugang im <b>Maschinenmodus</b> - also einer OHNE
    /// <c>TenantUserId</c> - fuer sich steht: er gilt als angemeldet, und er bekommt die Rechte-Buendel
    /// seiner Anwendung direkt, ohne Umweg ueber einen Benutzer.
    /// </summary>
    /// <remarks>
    /// Der Anlass ist ein Bericht aus einem Konsumenten (PRE246): ein POS-Agent koppelt sauber, wird am
    /// Hub authentifiziert und darf sich dann nicht registrieren - <c>ActAsService</c> wird verweigert.
    /// Der Bericht vermutete den Maschinenzweig als fehlend. Diese Tests pruefen genau das an der echten
    /// Klasse nach: traegt der Zweig, liegt die Ursache woanders.
    /// <para>
    /// <b>Warum der echte Kontext und InMemory:</b> das Repository loest seine ~45 Typparameter ueber die
    /// volle Schliessung des Sicherheits-Kontextes auf, ein verkleinerter Kontext wird dabei gar nicht
    /// erkannt. Und die Rechte-Abfragen projizieren korrelierte Teilmengen, was sich zu APPLY / LATERAL
    /// uebersetzt - das kann SQLite nicht. Siehe RoleInheritanceDuplicateTest, dieselbe Begruendung.
    /// </para>
    /// <para>
    /// <b>Was diese Tests NICHT koennen:</b> der InMemory-Provider wertet client-seitig aus, ein
    /// Uebersetzungsfehler faellt hier also nie auf. Wer eine dieser Abfragen anfasst, braucht dafuer
    /// zusaetzlich einen Lauf gegen eine echte Datenbank.
    /// </para>
    /// </remarks>
    [TestClass]
    public class ClientAppMachineAccessTest
    {
        private const string TenantName = "acme";
        private const string MachineLabel = "Kasse1-5684110770ae4622871d502f402abc58";
        private const string ServicePermission = "ActAsService";
        private const string AuthType = "API Key";

        private string dbName;

        [TestInitialize]
        public void Setup() => dbName = $"machineAccess_{Guid.NewGuid():N}";

        // --- Der gemeldete Fall ---------------------------------------------------------------

        [TestMethod]
        public void AMachineAccess_CountsAsAuthenticated()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);

            Assert.IsTrue(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "ein Zugang ohne TenantUserId IST die Identitaet - es gibt keinen Benutzer, gegen den man " +
                "pruefen koennte, und der Zugang selbst ist bereits auf Widerruf, Ablauf und abgeschaltete " +
                "Anwendung geprueft.");
        }

        [TestMethod]
        public void AMachineAccess_GetsThePermissionSetsOfItsApplication()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);

            var perms = world.Repository.GetPermissions(Labels(MachineLabel), AuthType)
                .Select(n => n.PermissionName).ToArray();

            CollectionAssert.Contains(perms, ServicePermission,
                "die Buendel der Anwendung gelten im Maschinenmodus DIREKT - ein Kassenterminal hat keine " +
                "Rollen, aus denen sich etwas schneiden liesse.");
        }

        // --- Die Gegenproben ------------------------------------------------------------------

        [TestMethod]
        public void ARevokedMachineAccess_DoesNotCount()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true, revoked: true);

            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "der Widerruf ist die einzige Handhabe gegen ein abhanden gekommenes Geraet.");
        }

        [TestMethod]
        public void AnExpiredMachineAccess_DoesNotCount()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true, expiresUtc: DateTime.UtcNow.AddDays(-1));

            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType));
        }

        [TestMethod]
        public void AMachineAccessOfADisabledApplication_DoesNotCount()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true, appEnabled: false);

            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "die Anwendung abzuschalten muss alle ihre Geraete stillegen, nicht nur die neuen.");
        }

        [TestMethod]
        public void AMachineAccessOfAnotherTenant_DoesNotCount()
        {
            var world = new World(dbName, "other");
            world.Seed(machine: true);

            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "der Mandant haengt an der ANWENDUNG - seit TenantUserId optional ist, gibt es keinen " +
                "Benutzer mehr, ueber den er sonst herkaeme.");
        }

        [TestMethod]
        public void AnUnknownLabel_DoesNotCount()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);

            Assert.IsFalse(
                world.Repository.IsAuthenticated(Labels("Kasse1-dd0b0427139c4f208f5c3e06cfdb1db3"), AuthType),
                "genau das passiert, wenn ein Geraet den Schluessel einer FRUEHEREN Kopplung weiterbenutzt.");
        }

        // --- Der Puffer ------------------------------------------------------------------------

        [TestMethod]
        public void AnAccessCreatedAfterAFailedCheck_IsSeenOnceTheAnswerExpires()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true, withAccess: false);

            // Die Reihenfolge des gemeldeten Falls: das Geraet fragt an, BEVOR es gekoppelt ist.
            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "ohne Zugang gibt es kein Ja - das ist der Ausgangszustand, nicht der Befund.");

            world.AddAccess();
            world.Clock.Advance(TimeSpan.FromSeconds(10));

            Assert.IsTrue(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "nach der Kopplung muss der Zugang gelten. Frueher galt die gemerkte Antwort bis zum " +
                "IEntityChangeSignal - und das ist ein OPTIONALER Dienst. Wo keiner registriert ist " +
                "(Hintergrunddienst, gRPC-Hub), sperrte ein einmal gemerktes Nein das Geraet bis zum " +
                "Prozessende aus. Genau so gemeldet worden.");
        }

        [TestMethod]
        public void WithinItsLifetime_TheAnswerIsStillBuffered()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true, withAccess: false);

            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType));

            world.AddAccess();
            world.Clock.Advance(TimeSpan.FromSeconds(1));

            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "die Gegenprobe zum Test darueber: der Puffer ist gegen die Reentry-Stuerme paralleler " +
                "Blazor-Lifecycle-Callbacks da und MUSS innerhalb seiner Frist greifen. Faellt dieser " +
                "Test, puffert gar nichts mehr und jede Rechtefrage geht an die Datenbank.");
        }

        [TestMethod]
        public void ARevocationTakesEffect_OnceTheAnswerExpires()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);

            Assert.IsTrue(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType));

            world.RevokeAccess();
            world.Clock.Advance(TimeSpan.FromSeconds(10));

            Assert.IsFalse(world.Repository.IsAuthenticated(Labels(MachineLabel), AuthType),
                "die schwerere Haelfte desselben Fehlers: ein gemerktes JA liess einen WIDERRUFENEN " +
                "Zugang weiterlaufen. Der Widerruf ist die einzige Handhabe gegen ein abhanden " +
                "gekommenes Geraet - er muss ohne Change-Signal und ohne Neustart greifen.");
        }

        // --- Testgeruest ----------------------------------------------------------------------

        /// <summary>Die Bezeichner, die eine Anwendung traegt: der blanke Name UND die App-User-Wicklung.</summary>
        private static string[] Labels(string label)
            => [label, string.Format(Global.AppUserKeyIndicatorFormat, label)];

        /// <summary>
        /// Mandant, Anwendung, Rechte-Buendel und Zugang - der kleinste Aufbau, in dem ein Maschinenzugang
        /// ueberhaupt etwas duerfen kann.
        /// </summary>
        // --- Externe Dienste: Zugangsdaten, flach ------------------------------------------------

        [TestMethod]
        public void FlatCredentials_TheOwnRowBeatsThePlatform()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            world.SeedCredentials(own: "own-key", platform: "platform-key", allowPlatform: true);

            Assert.AreEqual("own-key", world.Repository.GetExternalService("svc", true).ClientSecret);
        }

        [TestMethod]
        public void FlatCredentials_ThePlatformRowNeedsTheDefinitionsConsent()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            world.SeedCredentials(own: null, platform: "platform-key", allowPlatform: false);
            Assert.AreNotEqual("platform-key", world.Repository.GetExternalService("svc", true).ClientSecret);

            var other = new World($"{dbName}_allowed", TenantName);
            other.Seed(machine: true);
            other.SeedCredentials(own: null, platform: "platform-key", allowPlatform: true);
            Assert.AreEqual("platform-key", other.Repository.GetExternalService("svc", true).ClientSecret);
        }

        [TestMethod]
        public void FlatCredentials_ASecretLeftOnTheDefinition_NoLongerTakesEffect()
        {
            // Seit §93 gilt nur noch die Zeile; ein Rest an der Definition darf nicht still weiterwirken.
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            world.SeedCredentials(own: null, platform: null, allowPlatform: false, definitionSecret: "legacy-key");

            Assert.IsTrue(string.IsNullOrEmpty(world.Repository.GetExternalService("svc", true).ClientSecret));
        }

        // --- Umzug beim Start (§93) ---------------------------------------------------------------

        [TestMethod]
        public void Migration_MovesAGlobalSecretIntoThePlatformRow()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            var serviceId = world.SeedLegacyService("svc", ExternalServiceAuthenticationType.ApiKey, global: true, clientId: "X-Key", secret: "legacy-key");

            world.MigrateCredentials();

            using var check = world.Inspect();
            var service = check.ExternalOAuthServices.IgnoreQueryFilters().Single(n => n.OAuthServiceId == serviceId);
            Assert.AreEqual(string.Empty, service.ClientSecret, "The secret must leave the definition.");
            Assert.AreEqual("X-Key", service.ClientId, "The header name stays with the definition.");
            Assert.IsTrue(service.AllowPlatformCredentials, "Tenants used the global secret before - they keep doing so.");
            var row = check.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters().Single(n => n.OAuthServiceId == serviceId);
            Assert.IsNull(row.TenantId, "A global secret becomes the platform's.");
            Assert.AreEqual("legacy-key", world.Repository.GetExternalService("svc", true).ClientSecret,
                "The tenant still reaches the secret - now through the platform row.");
        }

        [TestMethod]
        public void Migration_MovesATenantsUserAndSecretIntoItsRow_AndRunsOnlyOnce()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            var serviceId = world.SeedLegacyService("basic", ExternalServiceAuthenticationType.Basic, global: false, clientId: "user-7", secret: "pw");

            world.MigrateCredentials();
            world.MigrateCredentials();

            using var check = world.Inspect();
            var service = check.ExternalOAuthServices.IgnoreQueryFilters().Single(n => n.OAuthServiceId == serviceId);
            Assert.AreEqual(string.Empty, service.ClientId, "For Basic the user belongs to the account.");
            Assert.AreEqual(1, check.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters().Count(n => n.OAuthServiceId == serviceId));
            var connection = world.Repository.GetExternalService("basic", true);
            Assert.AreEqual("user-7", connection.ClientId);
            Assert.AreEqual("pw", connection.ClientSecret);
        }

        [TestMethod]
        public void Migration_DoesNotOverwriteCredentialsAlreadySetInTheRow()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            world.SeedCredentials(own: "new-key", platform: null, allowPlatform: false, definitionSecret: "legacy-key");

            world.MigrateCredentials();

            Assert.AreEqual("new-key", world.Repository.GetExternalService("svc", true).ClientSecret);
            using var check = world.Inspect();
            Assert.AreEqual(string.Empty, check.ExternalOAuthServices.IgnoreQueryFilters().Single().ClientSecret,
                "The stale secret is cleared all the same.");
        }

        // --- Token-Zeilen aus 4.x (Issue External Services 01) --------------------------------------

        [TestMethod]
        public void AStaleTokenRow_DoesNotHideThePlatformCredentials()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            world.SeedCredentials(own: null, platform: "platform-key", allowPlatform: true);
            world.SeedTokenRow(world.ServiceId("svc"));

            Assert.AreEqual("platform-key", world.Repository.GetExternalService("svc", true).ClientSecret);
            world.Repository.GetBufferedToken("svc", false, false, out var connection, out _);
            Assert.AreEqual("platform-key", connection.ClientSecret, "Token and credentials come from the same row - the platform's.");
        }

        [TestMethod]
        public void Migration_RemovesTheStaleTokenRowOfAMovedPasswordService_AndStaysIdempotent()
        {
            // Der gemeldete Fall: Password-Grant, global, Zugangsdaten an der Definition, und der Mandant hatte schon ein Token.
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            var serviceId = world.SeedLegacyService("docs", ExternalServiceAuthenticationType.OAuthPasswordFlow, global: true, clientId: "user-7", secret: "pw");
            world.SeedTokenRow(serviceId);

            world.MigrateCredentials();
            world.MigrateCredentials();

            using (var check = world.Inspect())
            {
                var rows = check.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters().Where(n => n.OAuthServiceId == serviceId).ToList();
                Assert.AreEqual(1, rows.Count, "Only the platform row is left.");
                Assert.IsNull(rows[0].TenantId);
            }

            var connection = world.Repository.GetExternalService("docs", true);
            Assert.AreEqual("user-7", connection.ClientId);
            Assert.AreEqual("pw", connection.ClientSecret);
        }

        [TestMethod]
        public void Migration_RemovesStaleTokenRows_AlsoWhenTheCredentialsMovedInAnEarlierRun()
        {
            // Die Lage nach einem Start mit PRE280: umgezogen ist schon, die alte Zeile steht noch.
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            world.SeedCredentials(own: null, platform: "platform-key", allowPlatform: true);
            var serviceId = world.ServiceId("svc");
            world.SeedTokenRow(serviceId);

            world.MigrateCredentials();

            using var check = world.Inspect();
            Assert.IsFalse(check.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters().Any(n => n.OAuthServiceId == serviceId && n.TenantId != null));
        }

        [TestMethod]
        public void Migration_KeepsATokenRow_WhenNothingCoversIt()
        {
            // Ohne Plattform-Zustimmung deckt die Plattform-Zeile den Mandanten nicht ab - dann bleibt sein Token-Puffer.
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            world.SeedCredentials(own: null, platform: "platform-key", allowPlatform: false);
            var serviceId = world.ServiceId("svc");
            world.SeedTokenRow(serviceId);

            world.MigrateCredentials();

            using var check = world.Inspect();
            Assert.AreEqual(1, check.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters().Count(n => n.OAuthServiceId == serviceId && n.TenantId != null));
        }

        [TestMethod]
        public void Migration_LeavesTheLoginsOfAnAuthorizationCodeService()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);
            var serviceId = world.SeedLegacyService("oauth", ExternalServiceAuthenticationType.OAuthAuthorizationFlow, global: true, clientId: "app", secret: "app-secret");
            world.SeedTokenRow(serviceId);

            world.MigrateCredentials();

            using var check = world.Inspect();
            Assert.AreEqual(1, check.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters().Count(n => n.OAuthServiceId == serviceId && n.TenantId != null),
                "For Authorization-Code the tenant's row IS the login.");
            Assert.AreNotEqual(string.Empty, check.ExternalOAuthServices.IgnoreQueryFilters().Single(n => n.OAuthServiceId == serviceId).ClientSecret,
                "The app secret stays on the definition.");
        }

        // --- Mandanten-Wechsler auf einem flachen Host ---------------------------------------------

        [TestMethod]
        public void AFlatHost_ReturnsTheEligibleTenantsAsChildlessRoots_InTheSameOrder()
        {
            var world = new World(dbName, TenantName);
            world.SeedMember("alice", "zeta", "beta");

            var roots = world.Repository.GetRootTenants(["alice"], AuthType);
            var eligible = world.Repository.GetEligibleScopes(["alice"], AuthType).Select(n => n.ScopeName).ToArray();

            CollectionAssert.AreEqual(eligible, roots.Select(n => n.TenantName).ToArray(),
                "Wechsler und Mandantenpruefung muessen dieselben Mandanten in derselben Reihenfolge sehen.");
            Assert.IsTrue(roots.All(n => !n.HasAccessibleChildren && n.ParentTenantId == null && n.TenantId > 0));
        }

        [TestMethod]
        public void AFlatHost_ReturnsTheTenantOfAMachineAccessAsRoot()
        {
            var world = new World(dbName, TenantName);
            world.Seed(machine: true);

            var roots = world.Repository.GetRootTenants(Labels(MachineLabel), AuthType);

            CollectionAssert.AreEqual(new[] { TenantName }, roots.Select(n => n.TenantName).ToArray());
        }

        [TestMethod]
        public void AFlatHost_HasNoChildTenants()
        {
            var world = new World(dbName, TenantName);
            world.SeedMember("alice", "zeta");
            var root = world.Repository.GetRootTenants(["alice"], AuthType).Single();

            Assert.AreEqual(0, world.Repository.GetChildTenants(["alice"], AuthType, root.TenantId, root.CarriedRoleIds).Count);
        }

        private sealed class World
        {
            private readonly DbContextOptions<TestSecurityContext> options;
            private readonly string currentTenant;

            public World(string dbName, string currentTenant)
            {
                this.currentTenant = currentTenant;
                options = new DbContextOptionsBuilder<TestSecurityContext>()
                    .UseInMemoryDatabase(dbName).Options;
                var factory = new TestContextFactory(options, currentTenant);
                Clock = new TestClock();
                Repository = new TestRepository(factory, Clock);
            }

            public TestRepository Repository { get; }

            /// <summary>Die Uhr des Repositories - vorspulen statt schlafen.</summary>
            public TestClock Clock { get; }

            public void Seed(bool machine, bool revoked = false, DateTime? expiresUtc = null,
                bool appEnabled = true, bool withAccess = true)
            {
                using var ctx = New();
                // TenantNameLower von Hand: die Spalte ist in der Datenbank BERECHNET, der InMemory-Provider
                // rechnet sie nicht aus - ohne den Wert scheitert der Insert an "Required properties are
                // missing", und der Mandantenfilter fragt genau diese Spalte ab.
                var tenant = new Tenant
                {
                    TenantName = TenantName, DisplayName = TenantName,
                    TenantNameLower = TenantName.ToLowerInvariant()
                };
                ctx.Tenants.Add(tenant);
                ctx.SaveChanges();

                var template = new Sec.ClientAppTemplate { Name = "POS-Agent" };
                ctx.ClientAppTemplates.Add(template);
                ctx.SaveChanges();

                var permission = new Sec.Permission
                {
                    PermissionName = ServicePermission, TenantId = tenant.TenantId,
                    PermissionNameUniqueness = $"{tenant.TenantId}:{ServicePermission}"
                };
                ctx.Permissions.Add(permission);
                ctx.SaveChanges();

                var set = new Sec.AppPermissionSet
                {
                    ClientAppTemplateId = template.ClientAppTemplateId, Name = "Geraetedienst"
                };
                ctx.AppPermissionSets.Add(set);
                ctx.SaveChanges();

                ctx.AppPermissions.Add(new Sec.AppPermission
                {
                    AppPermissionSetId = set.AppPermissionSetId, PermissionId = permission.PermissionId
                });

                var app = new Sec.ClientApp
                {
                    TenantId = tenant.TenantId, ClientAppTemplateId = template.ClientAppTemplateId,
                    ClientName = "POS-Agent", ClientKey = "NywHKJr3", ClientSecret = "not-verified-here",
                    Enabled = appEnabled,
                    CreatedUtc = DateTime.UtcNow
                };
                ctx.ClientApps.Add(app);
                ctx.SaveChanges();

                ctx.ClientAppPermissions.Add(new Sec.ClientAppPermission
                {
                    ClientAppId = app.ClientAppId, AppPermissionSetId = set.AppPermissionSetId
                });
                ctx.SaveChanges();

                if (withAccess)
                {
                    AddAccess(ctx, machine, revoked, expiresUtc);
                }
            }

            /// <summary>Ein Dienst im alten Stil: das Geheimnis an der Definition (Systemschluessel - die Testmandanten haben kein eigenes Passwort).</summary>
            public int SeedLegacyService(string name, ExternalServiceAuthenticationType type, bool global, string clientId, string secret)
            {
                using var ctx = New();
                var tenant = ctx.Tenants.Single(n => n.TenantName == TenantName);
                var service = new FlatExternalOAuthService
                {
                    UniqueConnectionName = name, CalculatedUniqueServiceName = global ? $"GLOBAL{name}" : $"T{tenant.TenantId}-{name}",
                    AuthorizationEndpoint = string.Empty, TokenEndpoint = string.Empty, RevocationEndpoint = string.Empty,
                    ClientId = clientId, ClientSecret = secret.Encrypt(), Scope = string.Empty,
                    Global = global, TenantId = global ? null : tenant.TenantId, AuthenticationType = type
                };
                ctx.ExternalOAuthServices.Add(service);
                ctx.SaveChanges();
                return service.OAuthServiceId;
            }

            /// <summary>Der Umzug, wie ihn der Start-Dienst ausfuehrt.</summary>
            public void MigrateCredentials()
            {
                using var ctx = New();
                ExternalServiceCredentialMigrator.Run(ctx, Repository, NullLogger.Instance, default);
            }

            /// <summary>Ein Kontext zum Nachsehen.</summary>
            public TestSecurityContext Inspect() => New();

            /// <summary>
            /// Eine Token-Zeile im Stil von 4.x fuer den aktuellen Mandanten: ein Token, aber keine Zugangsdaten.
            /// </summary>
            public void SeedTokenRow(int serviceId)
            {
                using var ctx = New();
                var tenant = ctx.Tenants.Single(n => n.TenantName == TenantName);
                ctx.ExternalOAuthServiceTenantLogins.Add(new FlatExternalOAuthServiceTenantLogin
                {
                    OAuthServiceId = serviceId, TenantId = tenant.TenantId, Token = "{}", Inheritable = true
                });
                ctx.SaveChanges();
            }

            /// <summary>Die Id des Dienstes "svc" aus <see cref="SeedCredentials"/>.</summary>
            public int ServiceId(string name)
            {
                using var ctx = New();
                return ctx.ExternalOAuthServices.IgnoreQueryFilters().Single(n => n.UniqueConnectionName == name).OAuthServiceId;
            }

            /// <summary>Der globale ApiKey-Dienst "svc" und die angegebenen Zugangsdaten-Zeilen (Systemschluessel).</summary>
            public void SeedCredentials(string own, string platform, bool allowPlatform, string definitionSecret = null)
            {
                using var ctx = New();
                var tenant = ctx.Tenants.Single(n => n.TenantName == TenantName);
                var service = new FlatExternalOAuthService
                {
                    UniqueConnectionName = "svc", CalculatedUniqueServiceName = "GLOBALsvc",
                    AuthorizationEndpoint = string.Empty, TokenEndpoint = string.Empty, RevocationEndpoint = string.Empty,
                    ClientId = "X-Key", ClientSecret = definitionSecret?.Encrypt() ?? string.Empty, Scope = string.Empty,
                    Global = true, TenantId = null,
                    AuthenticationType = ExternalServiceAuthenticationType.ApiKey, AllowPlatformCredentials = allowPlatform
                };
                ctx.ExternalOAuthServices.Add(service);
                ctx.SaveChanges();

                void Row(int? tenantId, string key)
                    => ctx.ExternalOAuthServiceTenantLogins.Add(new FlatExternalOAuthServiceTenantLogin
                    {
                        OAuthServiceId = service.OAuthServiceId, TenantId = tenantId, Token = "{}",
                        CredentialJson = ExternalServiceCredentials.Protect(new ExternalServiceCredential { Secret = key }, v => v.Encrypt())
                    });

                if (own != null) Row(tenant.TenantId, own);
                if (platform != null) Row(null, platform);
                ctx.SaveChanges();
            }

            /// <summary>Ein Benutzer mit Mitgliedschaft in den genannten Mandanten (fehlende werden angelegt).</summary>
            public void SeedMember(string userName, params string[] tenantNames)
            {
                using var ctx = New();
                var user = new Sec.User { UserName = userName };
                ctx.Users.Add(user);
                ctx.SaveChanges();
                foreach (var name in tenantNames)
                {
                    var tenant = ctx.Tenants.FirstOrDefault(n => n.TenantName == name);
                    if (tenant == null)
                    {
                        tenant = new Tenant { TenantName = name, DisplayName = name, TenantNameLower = name.ToLowerInvariant() };
                        ctx.Tenants.Add(tenant);
                        ctx.SaveChanges();
                    }

                    ctx.TenantUsers.Add(new Sec.TenantUser { UserId = user.UserId, TenantId = tenant.TenantId });
                }

                ctx.SaveChanges();
            }

            /// <summary>Haengt den Zugang nachtraeglich an - fuer die Reihenfolge "erst fragen, dann koppeln".</summary>
            public void AddAccess()
            {
                using var ctx = New();
                AddAccess(ctx, machine: true, revoked: false, expiresUtc: null);
            }

            /// <summary>Widerruft den Zugang nachtraeglich - der Fall "Geraet abhanden gekommen".</summary>
            public void RevokeAccess()
            {
                using var ctx = New();
                var access = ctx.ClientAppAccesses.First(n => n.Label == MachineLabel);
                access.RevokedUtc = DateTime.UtcNow;
                ctx.SaveChanges();
            }

            private static void AddAccess(TestSecurityContext ctx, bool machine, bool revoked,
                DateTime? expiresUtc)
            {
                var app = ctx.ClientApps.First();
                ctx.ClientAppAccesses.Add(new Sec.ClientAppAccess
                {
                    ClientAppId = app.ClientAppId,
                    // Der Maschinenmodus IST die fehlende TenantUserId - mehr unterscheidet ihn nicht.
                    TenantUserId = null,
                    Label = MachineLabel,
                    DeviceLabel = "Kasse 1",
                    SecretHash = "not-verified-here",
                    CreatedUtc = DateTime.UtcNow,
                    ExpiresUtc = expiresUtc,
                    RevokedUtc = revoked ? DateTime.UtcNow : null
                });
                ctx.SaveChanges();
            }

            private TestSecurityContext New() => TestContextFactory.Build(options, currentTenant);
        }

        /// <summary>
        /// Das echte Repository, nur mit steuerbarer Uhr: der Puffer soll nachweislich ABLAUFEN, und ein
        /// Test, der dafuer fuenf Sekunden verschlaeft, wird irgendwann uebersprungen.
        /// </summary>
        private sealed class TestRepository : Basic.Security.DbSecurityRepository<TestSecurityContext>
        {
            private readonly TimeProvider clock;

            public TestRepository(Shared.DependencyInjection.IToolkitContextFactory contextFactory,
                TimeProvider clock)
                : base(contextFactory,
                    NullLogger<Basic.Security.DbSecurityRepository<TestSecurityContext>>.Instance)
                => this.clock = clock;

            protected override TimeProvider Clock => clock;
        }

        /// <summary>Eine Uhr, die nur vorwaerts geht, wenn der Test es sagt.</summary>
        public sealed class TestClock : TimeProvider
        {
            private DateTimeOffset now = new(2026, 9, 16, 20, 0, 0, TimeSpan.Zero);

            public override DateTimeOffset GetUtcNow() => now;

            public void Advance(TimeSpan by) => now = now.Add(by);
        }

        /// <summary>
        /// Reicht bei jedem Vorgang einen frischen Kontext heraus - genau wie die echte Fabrik. Die
        /// InMemory-Ablage haengt am Namen, alle Kontexte sehen also dieselben Daten.
        /// </summary>
        internal sealed class TestContextFactory : Shared.DependencyInjection.IToolkitContextFactory
        {
            private readonly DbContextOptions<TestSecurityContext> options;
            private readonly string currentTenant;

            public TestContextFactory(DbContextOptions<TestSecurityContext> options, string currentTenant)
            {
                this.options = options;
                this.currentTenant = currentTenant;
            }

            public static TestSecurityContext Build(DbContextOptions<TestSecurityContext> options,
                string currentTenant)
                => new(new FixedScope(currentTenant), new NoUser(),
                    NullLogger<TestSecurityContext>.Instance,
                    Microsoft.Extensions.Options.Options.Create(new DbContextModelBuilderOptions<TestSecurityContext>()), options);

            public T Create<T>() where T : class => (T)(object)Build(options, currentTenant);

            public Shared.DependencyInjection.IContextLease<T> Lease<T>() where T : class
            {
                var ctx = Build(options, currentTenant);
                return new ContextLease<T>((T)(object)ctx, ctx);
            }

            private sealed class ContextLease<T> : Shared.DependencyInjection.IContextLease<T> where T : class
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

        /// <summary>Der Mandant einer Maschine steht fest - sie hat kein Mandantensegment in der Route.</summary>
        private sealed class FixedScope : PermissionScopeBase
        {
            private readonly string scope;

            public FixedScope(string scope) => this.scope = scope;

            protected override string GetPermissionScopePrefix() => scope;

            protected override void SetPermissionScopePrefix(string newScope, bool asTemporary)
                => throw new NotSupportedException("Der Mandant einer Maschine wechselt nicht.");
        }

        /// <summary>Kein angemeldeter Mensch - genau der Zustand, um den es hier geht.</summary>
        private sealed class NoUser : IContextUserProvider
        {
            public ClaimsPrincipal User { get; } = new(new ClaimsIdentity());

            public IDictionary<string, object> RouteData { get; } = new Dictionary<string, object>();

            public string RequestPath => "/";

            public IServiceProvider Services => null;
        }

        /// <summary>
        /// Der echte Sicherheits-Kontext, nur mit der berechneten Spalte als gewoehnlicher gefuehrt: der
        /// InMemory-Provider rechnet <c>lower(TenantName)</c> nicht aus, und die Mandantenfilter fragen
        /// genau diese Spalte ab.
        /// </summary>
        public class TestSecurityContext : Basic.SecurityContext<TestSecurityContext>
        {
            public TestSecurityContext(IPermissionScope tenantProvider, IContextUserProvider userProvider,
                Microsoft.Extensions.Logging.ILogger<TestSecurityContext> logger,
                IOptions<DbContextModelBuilderOptions<TestSecurityContext>> modelBuilderOptions,
                DbContextOptions<TestSecurityContext> options)
                : base(tenantProvider, userProvider, logger, modelBuilderOptions, options)
            {
            }

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                modelBuilder.Entity<Tenant>().Property(t => t.TenantNameLower).ValueGeneratedNever();
                // Berechnete Spalte: der Test setzt den eindeutigen Dienstnamen selbst.
                modelBuilder.Entity<FlatExternalOAuthService>().Property(s => s.CalculatedUniqueServiceName).ValueGeneratedNever();
            }
        }
    }
}
