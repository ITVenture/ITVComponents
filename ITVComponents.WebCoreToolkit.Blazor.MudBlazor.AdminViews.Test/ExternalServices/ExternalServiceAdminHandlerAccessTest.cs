using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.TenantSecurityViews.ViewModels;
using ITVComponents.WebCoreToolkit.Blazor.Paging;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.FlatTenantModels;
using ITVComponents.WebCoreToolkit.Models.ExternalServiceConnect;
using ITVComponents.Security;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.ExternalOAuthServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Tenant = ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.Tenant;

namespace ITVComponents.WebCoreToolkit.Blazor.MudBlazor.AdminViews.Test.ExternalServices
{
    /// <summary>
    /// Nagelt die Mandantengrenze des Blazor-<c>ExternalServiceAdminHandler</c> fest: Sysadmin erreicht alles, ein
    /// Mandanten-Admin liest die eigenen und die globalen Dienste und aendert nur die eigenen.
    /// </summary>
    /// <remarks>
    /// Der Handler arbeitet mit <c>ShowAllTenants</c> - der Mandantenfilter des Kontexts greift also NICHT, und
    /// <c>AccessibleServices</c> ist die einzige Grenze. Vorher pruefte er bei Bearbeiten, Loeschen, Details und Test
    /// nur die Id: ein Mandanten-Admin konnte per Id fremde und globale Dienste aendern (Leitfaden §84.3).
    /// <para>
    /// <b>Warum der echte Kontext und InMemory:</b> der Handler ist ueber die volle Schliessung des
    /// Sicherheitskontexts generisch, ein verkleinerter Kontext passt nicht hinein. Der InMemory-Provider wertet
    /// client-seitig aus - ein Uebersetzungsfehler der Abfragen faellt hier also nie auf, nur die Logik der Grenze.
    /// </para>
    /// </remarks>
    [TestClass]
    public class ExternalServiceAdminHandlerAccessTest
    {
        private const string Own = "acme";
        private const string Foreign = "contoso";
        private const string View = "Services.Connections.View";
        private const string Write = "Services.Connections.Write";
        private const string ManageCredentials = "Services.Connections.ManageCredentials";

        private static readonly ClaimsPrincipal Caller = new(new ClaimsIdentity());
        private static readonly ListQuery All = new() { PageSize = 100 };

        private World world = null!;

        [TestInitialize]
        public void Setup() => world = World.Seed($"externalServices_{Guid.NewGuid():N}");

        // --- Lesen ---------------------------------------------------------------------------

        [TestMethod]
        public async Task ATenantAdmin_ListsOwnAndGlobalServices_ButNotForeignOnes()
        {
            var handler = world.Handler(Own, Write);

            var names = (await handler.ListAsync(Caller, All)).Items.Select(n => n.UniqueConnectionName).ToArray();

            CollectionAssert.AreEquivalent(new[] { "own", "global" }, names);
        }

        [TestMethod]
        public async Task ATenantAdmin_GetsNoDetailsOfAForeignService()
        {
            var handler = world.Handler(Own, View);

            Assert.IsNull(await handler.GetDetailsAsync(Caller, world.ForeignServiceId));
            Assert.IsNotNull(await handler.GetDetailsAsync(Caller, world.GlobalServiceId), "Global services are readable.");
            var own = await handler.GetDetailsAsync(Caller, world.OwnServiceId);
            Assert.IsNotNull(own);
            CollectionAssert.AreEqual(new[] { "client_id" }, own!.TokenRequestParameters!.Select(n => n.Key).ToArray(),
                "The details must carry the parameters - they are loaded explicitly on an untracked entity.");
        }

        [TestMethod]
        public async Task ATenantAdmin_SeesNoParametersOfAForeignService()
        {
            var handler = world.Handler(Own, View);

            Assert.AreEqual(0, (await handler.ListParametersAsync(Caller, world.ForeignServiceId, All)).TotalCount);
            Assert.AreEqual(1, (await handler.ListParametersAsync(Caller, world.OwnServiceId, All)).TotalCount);
        }

        [TestMethod]
        public async Task WithoutATenant_NothingIsVisible()
        {
            // "TenantId == currentTenantId" mit null wuerde sonst genau die globalen Dienste treffen
            var handler = world.Handler(null, Write);

            Assert.AreEqual(0, (await handler.ListAsync(Caller, All)).TotalCount);
            Assert.IsNull(await handler.GetDetailsAsync(Caller, world.GlobalServiceId));
        }

        // --- Schreiben -----------------------------------------------------------------------

        [TestMethod]
        public async Task ATenantAdmin_CanNeitherUpdateNorDeleteForeignOrGlobalServices()
        {
            var handler = world.Handler(Own, Write);

            foreach (var id in new[] { world.ForeignServiceId, world.GlobalServiceId })
            {
                Assert.IsNull(await handler.UpdateAsync(Caller, Rename(id, "hijacked")), $"Service {id} was updated.");
                Assert.IsFalse(await handler.DeleteAsync(Caller, id), $"Service {id} was deleted.");
            }

            using var db = world.Inspect();
            Assert.AreEqual(3, db.ExternalOAuthServices.Count());
            Assert.IsFalse(db.ExternalOAuthServices.Any(n => n.UniqueConnectionName == "hijacked"));
        }

        [TestMethod]
        public async Task ATenantAdmin_UpdatesAndDeletesTheOwnService()
        {
            var handler = world.Handler(Own, Write);

            Assert.IsNotNull(await handler.UpdateAsync(Caller, Rename(world.OwnServiceId, "renamed")));
            using (var db = world.Inspect())
            {
                Assert.AreEqual("renamed", db.ExternalOAuthServices.Single(n => n.OAuthServiceId == world.OwnServiceId).UniqueConnectionName);
            }

            Assert.IsTrue(await handler.DeleteAsync(Caller, world.OwnServiceId));
        }

        [TestMethod]
        public void TheTenantFilter_LetsGlobalServicesThrough_ButNoForeignOnes()
        {
            // Der Laufzeitweg (GetExternalService, GetBufferedToken) liest ohne Trust-Override - der Filter allein
            // entscheidet, ob ein Mandant einen globalen Dienst (die App der Plattform) findet.
            using var db = world.SignedInContext(Own);
            Assert.IsTrue(db.FilterAvailable, "Without a signed-in user the filter does not apply - the test would prove nothing.");

            var visible = db.ExternalOAuthServices.Select(n => n.UniqueConnectionName).OrderBy(n => n).ToArray();

            Assert.AreEqual("global,own", string.Join(",", visible));
        }

        [TestMethod]
        public async Task ASecretParameter_IsStoredEncryptedAndNeverReadBack()
        {
            var handler = world.Handler(Own, Write);

            var result = await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceId = world.OwnServiceId, ParameterName = "api_key", ParameterValue = "s3cret", IsSecret = true
            });

            Assert.IsTrue(result.Success, result.Error);
            Assert.IsNull(result.Parameter!.ParameterValue, "A secret must not come back to the view.");
            Assert.IsTrue(result.Parameter.HasValue);
            using (var db = world.Inspect())
            {
                var stored = db.ExternalOAuthServices.Include(n => n.TokenParameters)
                    .Single(n => n.OAuthServiceId == world.OwnServiceId).TokenParameters.Single(n => n.ParameterName == "api_key");
                Assert.IsTrue(stored.IsSecret);
                Assert.AreEqual($"enc[{Own}]:s3cret", stored.ParameterValue, "Encrypted with the key of the service's tenant.");
            }

            var listed = await handler.ListParametersAsync(Caller, world.OwnServiceId, All);
            var secret = listed.Items.Single(n => n.ParameterName == "api_key");
            Assert.IsNull(secret.ParameterValue);
            Assert.AreEqual("a", listed.Items.Single(n => n.ParameterName == "client_id").ParameterValue,
                "A parameter that is not secret stays readable.");
        }

        [TestMethod]
        public async Task ASecretParameter_KeepsItsValueWhenSavedEmpty_AndIsNotSilentlyMadePlain()
        {
            var handler = world.Handler(Own, Write);
            var saved = (await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceId = world.OwnServiceId, ParameterName = "password", ParameterValue = "pw", IsSecret = true
            })).Parameter!;

            // Name aendern, Wert leer: das Geheimnis bleibt.
            var renamed = await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceParameterId = saved.OAuthServiceParameterId, OAuthServiceId = world.OwnServiceId,
                ParameterName = "pass", ParameterValue = null, IsSecret = true
            });
            Assert.IsTrue(renamed.Success, renamed.Error);

            // Auf Klartext ohne neuen Wert: abgelehnt.
            var plain = await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceParameterId = saved.OAuthServiceParameterId, OAuthServiceId = world.OwnServiceId,
                ParameterName = "pass", ParameterValue = null, IsSecret = false
            });
            Assert.IsFalse(plain.Success);

            using var db = world.Inspect();
            var stored = db.ExternalOAuthServices.Include(n => n.TokenParameters)
                .Single(n => n.OAuthServiceId == world.OwnServiceId).TokenParameters.Single(n => n.ParameterName == "pass");
            Assert.IsTrue(stored.IsSecret);
            Assert.AreEqual($"enc[{Own}]:pw", stored.ParameterValue);
        }

        [TestMethod]
        public async Task MarkingAPlainParameterSecret_EncryptsTheExistingValue()
        {
            var handler = world.Handler(Own, Write);
            var existing = (await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceId = world.OwnServiceId, ParameterName = "organization", ParameterValue = "acme"
            })).Parameter!;
            Assert.AreEqual("acme", existing.ParameterValue);

            var result = await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceParameterId = existing.OAuthServiceParameterId, OAuthServiceId = world.OwnServiceId,
                ParameterName = "organization", ParameterValue = null, IsSecret = true
            });

            Assert.IsTrue(result.Success, result.Error);
            using var db = world.Inspect();
            Assert.AreEqual($"enc[{Own}]:acme", db.ExternalOAuthServices.Include(n => n.TokenParameters)
                .Single(n => n.OAuthServiceId == world.OwnServiceId).TokenParameters
                .Single(n => n.ParameterName == "organization").ParameterValue);
        }

        [TestMethod]
        public void DecryptingTheConnection_LeavesTheBufferedArrayAlone()
        {
            var shared = new[]
            {
                new KeyValuePair<string, string>("audience", "api"),
                new KeyValuePair<string, string>("client_secret", "cipher")
            };
            var connection = new ITVComponents.WebCoreToolkit.Models.ExternalServiceConnect.ExternalServiceConnection
            {
                TokenRequestParameters = shared,
                SecretTokenRequestParameters = new[] { "client_secret" }
            };

            connection.DecryptTokenRequestParameters(v => v == "cipher" ? "plain" : throw new InvalidOperationException(v));

            Assert.AreEqual("plain", connection.TokenRequestParameters.Single(n => n.Key == "client_secret").Value);
            Assert.AreEqual("api", connection.TokenRequestParameters.Single(n => n.Key == "audience").Value);
            Assert.AreEqual("cipher", shared[1].Value, "The shared (buffered) array must not receive plain text.");
        }

        [TestMethod]
        public async Task ATenantAdmin_CanNotTouchTheParametersOfForeignOrGlobalServices()
        {
            var handler = world.Handler(Own, Write);

            foreach (var id in new[] { world.ForeignServiceId, world.GlobalServiceId })
            {
                var result = await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
                {
                    OAuthServiceId = id, ParameterName = "organization", ParameterValue = "evil"
                });
                Assert.IsFalse(result.Success, $"A parameter was added to service {id}.");
            }

            Assert.IsFalse(await handler.DeleteParameterAsync(Caller, world.ForeignServiceId, world.ForeignParameterId));

            using var db = world.Inspect();
            var foreign = db.ExternalOAuthServices.Include(n => n.TokenParameters).Single(n => n.OAuthServiceId == world.ForeignServiceId);
            Assert.AreEqual(1, foreign.TokenParameters.Count, "The parameter of the foreign service was deleted.");
            Assert.IsFalse(db.ExternalOAuthServices.Include(n => n.TokenParameters)
                .Single(n => n.OAuthServiceId == world.GlobalServiceId).TokenParameters.Any());
        }

        [TestMethod]
        public async Task ATenantAdmin_CreatesForTheOwnTenant_WhateverTheInputSays()
        {
            var handler = world.Handler(Own, Write);

            var created = await handler.CreateAsync(Caller, new ExternalOAuthServiceViewModel
            {
                UniqueConnectionName = "smuggled", Global = true, TenantId = world.ForeignTenantId,
                AuthenticationType = ExternalServiceAuthenticationType.OAuthClientCredentialsFlow
            });

            Assert.IsNotNull(created);
            using var db = world.Inspect();
            var row = db.ExternalOAuthServices.Single(n => n.UniqueConnectionName == "smuggled");
            Assert.IsFalse(row.Global);
            Assert.AreEqual(world.OwnTenantId, row.TenantId);
        }

        [TestMethod]
        public async Task ASysadmin_ReachesEveryService()
        {
            var handler = world.Handler(Own, Write, "Sysadmin");

            Assert.AreEqual(3, (await handler.ListAsync(Caller, All)).TotalCount);
            Assert.IsNotNull(await handler.UpdateAsync(Caller, Rename(world.ForeignServiceId, "by-sysadmin")));
            Assert.IsTrue((await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceId = world.GlobalServiceId, ParameterName = "organization", ParameterValue = "itv"
            })).Success);
        }

        // --- Logins eines globalen Dienstes ----------------------------------------------------

        [TestMethod]
        public async Task OnAGlobalService_ATenantAdminSeesAndRevokesOnlyTheOwnLogin()
        {
            var handler = world.Handler(Own, Write);

            var logins = (await handler.ListLoginsAsync(Caller, world.GlobalServiceId, All)).Items;
            CollectionAssert.AreEqual(new[] { world.OwnTenantId }, logins.Select(n => n.TenantId).ToArray());

            Assert.IsFalse(await handler.RevokeLoginAsync(Caller, world.ForeignLoginId));
            Assert.IsTrue(await handler.RevokeLoginAsync(Caller, world.OwnLoginId));

            using var db = world.Inspect();
            Assert.IsFalse(db.ExternalOAuthServiceTenantLogins.Single(n => n.ExternalOAuthServiceTenantLoginId == world.ForeignLoginId).Revoked);
        }

        // --- Zugangsdaten (Phase 4) -------------------------------------------------------------

        [TestMethod]
        public async Task ATenantAdmin_StoresOwnCredentialsForAGlobalService_WithTheTenantsKey()
        {
            var handler = world.Handler(Own, Write);

            var result = await handler.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, User = "client-1", Secret = "s3cret"
            });

            Assert.IsTrue(result.Success, result.Error);
            using var db = world.Inspect();
            var row = db.ExternalOAuthServiceTenantLogins.Single(n => n.OAuthServiceId == world.GlobalServiceId && n.TenantId == world.OwnTenantId);
            StringAssert.StartsWith(row.CredentialJson, $"enc[{Own}]:", "Encrypted with the key of the row's owner.");
            var stored = ExternalServiceCredentials.Unprotect(row.CredentialJson, v => v.Substring($"enc[{Own}]:".Length));
            Assert.AreEqual("client-1", stored!.User);
            Assert.AreEqual("s3cret", stored.Secret);
            Assert.AreEqual("{}", row.Token, "A token fetched with other credentials does not belong to the new ones.");
        }

        [TestMethod]
        public async Task SavingCredentialsWithoutASecret_KeepsTheStoredOne()
        {
            var handler = world.Handler(Own, Write);
            await handler.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, User = "client-1", Secret = "s3cret"
            });

            var result = await handler.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, User = "client-2", Secret = null
            });

            Assert.IsTrue(result.Success, result.Error);
            using var db = world.Inspect();
            var row = db.ExternalOAuthServiceTenantLogins.Single(n => n.OAuthServiceId == world.GlobalServiceId && n.TenantId == world.OwnTenantId);
            var stored = ExternalServiceCredentials.Unprotect(row.CredentialJson, v => v.Substring($"enc[{Own}]:".Length));
            Assert.AreEqual("client-2", stored!.User);
            Assert.AreEqual("s3cret", stored.Secret);
        }

        [TestMethod]
        public async Task OnlyASysadmin_SetsPlatformCredentials()
        {
            var tenantAdmin = world.Handler(Own, Write);
            Assert.IsFalse((await tenantAdmin.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, Platform = true, User = "p", Secret = "p"
            })).Success);

            var sysadmin = world.Handler(Own, Write, "Sysadmin");
            var result = await sysadmin.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, Platform = true, User = "p", Secret = "platform-secret"
            });

            Assert.IsTrue(result.Success, result.Error);
            using var db = world.Inspect();
            var row = db.ExternalOAuthServiceTenantLogins.Single(n => n.OAuthServiceId == world.GlobalServiceId && n.TenantId == null);
            Assert.AreEqual("platform-secret", ExternalServiceCredentials.Unprotect(row.CredentialJson, v => v.Decrypt())!.Secret,
                "The platform row is encrypted with the system key.");
        }

        [TestMethod]
        public async Task ATenantAdmin_CanNotDeleteForeignCredentials()
        {
            var handler = world.Handler(Own, Write);

            Assert.IsFalse(await handler.DeleteCredentialsAsync(Caller, world.ForeignLoginId));
            Assert.IsTrue(await handler.DeleteCredentialsAsync(Caller, world.OwnLoginId));

            using var db = world.Inspect();
            Assert.IsTrue(db.ExternalOAuthServiceTenantLogins.Any(n => n.ExternalOAuthServiceTenantLoginId == world.ForeignLoginId));
        }

        // --- Rechte ----------------------------------------------------------------------------

        [TestMethod]
        public async Task ReadingDoesNotPermitWriting()
        {
            var handler = world.Handler(Own, View);

            Assert.IsNull(await handler.UpdateAsync(Caller, Rename(world.OwnServiceId, "renamed")));
            Assert.IsFalse(await handler.DeleteAsync(Caller, world.OwnServiceId));
            Assert.IsFalse((await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceId = world.OwnServiceId, ParameterName = "organization"
            })).Success);
        }

        // --- Nur eigene Zugangsdaten (Services.Connections.ManageCredentials, Leitfaden §133) ---------

        [TestMethod]
        public async Task ACredentialManager_SeesTheServices_AndKeepsTheOwnCredentials()
        {
            var handler = world.Handler(Own, ManageCredentials);

            CollectionAssert.AreEquivalent(new[] { "own", "global" },
                (await handler.ListAsync(Caller, All)).Items.Select(n => n.UniqueConnectionName).ToArray());
            Assert.IsNotNull(await handler.GetDetailsAsync(Caller, world.GlobalServiceId));
            CollectionAssert.AreEqual(new[] { world.OwnTenantId },
                (await handler.ListLoginsAsync(Caller, world.GlobalServiceId, All)).Items.Select(n => n.TenantId).ToArray());

            var saved = await handler.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, User = "client-1", Secret = "s3cret"
            });
            Assert.IsTrue(saved.Success, saved.Error);
            Assert.IsFalse(await handler.RevokeLoginAsync(Caller, world.ForeignLoginId));
            Assert.IsTrue(await handler.RevokeLoginAsync(Caller, world.OwnLoginId));
            Assert.IsFalse(await handler.DeleteCredentialsAsync(Caller, world.ForeignLoginId));
            Assert.IsTrue(await handler.DeleteCredentialsAsync(Caller, world.OwnLoginId));
        }

        [TestMethod]
        public async Task ACredentialManager_ChangesNoDefinitionParameterOrPlatformRow()
        {
            var handler = world.Handler(Own, ManageCredentials);

            Assert.IsNull(await handler.CreateAsync(Caller, Rename(0, "new")));
            Assert.IsNull(await handler.UpdateAsync(Caller, Rename(world.OwnServiceId, "renamed")));
            Assert.IsFalse(await handler.DeleteAsync(Caller, world.OwnServiceId));
            Assert.AreEqual(0, (await handler.ListParametersAsync(Caller, world.OwnServiceId, All)).TotalCount,
                "Token parameters belong to the definition.");
            Assert.IsFalse((await handler.SaveParameterAsync(Caller, new ExternalOAuthServiceParameterViewModel
            {
                OAuthServiceId = world.OwnServiceId, ParameterName = "organization"
            })).Success);
            Assert.IsFalse((await handler.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, Platform = true, User = "p", Secret = "p"
            })).Success);

            using var db = world.Inspect();
            Assert.AreEqual(3, db.ExternalOAuthServices.Count());
            Assert.IsFalse(db.ExternalOAuthServiceTenantLogins.Any(n => n.TenantId == null));
        }

        [TestMethod]
        public async Task ReadingDoesNotPermitKeepingCredentials()
        {
            var handler = world.Handler(Own, View);

            Assert.IsFalse((await handler.SaveCredentialsAsync(Caller, new ExternalServiceCredentialInputViewModel
            {
                OAuthServiceId = world.GlobalServiceId, User = "client-1", Secret = "s3cret"
            })).Success);
            Assert.IsFalse(await handler.RevokeLoginAsync(Caller, world.OwnLoginId));
            Assert.IsFalse(await handler.DeleteCredentialsAsync(Caller, world.OwnLoginId));
        }

        [TestMethod]
        public async Task AnAuthorizationCodeService_IsConnected_AsTheRuntimeResolvesIt()
        {
            using (var db = world.Inspect())
            {
                // Die eigene Zeile ist widerrufen, die fremde nicht: der alte Stand haette "verbunden" gemeldet, sobald
                // irgendeine Zeile gilt. Massgeblich ist jetzt, was das Repository fuer den Mandanten aufloest - im Baum
                // auch eine vererbte Zeile eines Vorfahren, sonst die Plattform-Zeile, falls erlaubt.
                db.ExternalOAuthServices.Single(n => n.OAuthServiceId == world.GlobalServiceId).AuthenticationType =
                    ExternalServiceAuthenticationType.OAuthAuthorizationFlow;
                db.ExternalOAuthServiceTenantLogins.Single(n => n.ExternalOAuthServiceTenantLoginId == world.OwnLoginId).Revoked = true;
                db.SaveChanges();
            }

            var asked = new List<string>();
            var inherited = (await world.Handler(Own, Tokens(name => { asked.Add(name); return new TranslatedTokenResponse { AccessToken = "inherited" }; }), ManageCredentials)
                .GetDetailsAsync(Caller, world.GlobalServiceId))!;
            Assert.IsTrue(inherited.IsConnected, "A token the runtime resolves (e.g. inherited from a parent) connects.");
            Assert.AreEqual(ExternalServiceConnectionSource.Inherited, inherited.ConnectionSource, "Without an own login, it comes from above.");
            string expectedName;
            using (var db = world.Inspect())
            {
                var service = db.ExternalOAuthServices.Single(n => n.OAuthServiceId == world.GlobalServiceId);
                expectedName = string.IsNullOrEmpty(service.CalculatedUniqueServiceName) ? service.UniqueConnectionName : service.CalculatedUniqueServiceName;
            }

            CollectionAssert.AreEqual(new[] { expectedName }, asked, "The repository is asked for this very service.");

            // Der fremde Mandant hat eine eigene, gueltige Zeile: die gilt, ohne das Repository zu fragen (es wuerde werfen).
            var own = (await world.Handler(Foreign, ManageCredentials).GetDetailsAsync(Caller, world.GlobalServiceId))!;
            Assert.AreEqual(ExternalServiceConnectionSource.Own, own.ConnectionSource);
            Assert.IsTrue(own.IsConnected);

            Assert.AreEqual(ExternalServiceConnectionSource.None, (await world.Handler(Own, Tokens(_ => null), ManageCredentials)
                .GetDetailsAsync(Caller, world.GlobalServiceId))!.ConnectionSource);
            Assert.IsFalse((await world.Handler(Own, Tokens(_ => null), ManageCredentials)
                .GetDetailsAsync(Caller, world.GlobalServiceId))!.IsConnected, "No resolved token, not connected - whatever other tenants have.");
            Assert.IsFalse((await world.Handler(Own, Tokens(_ => new TranslatedTokenResponse()), ManageCredentials)
                .GetDetailsAsync(Caller, world.GlobalServiceId))!.IsConnected, "An emptied token (revoked) does not connect.");
            Assert.IsFalse((await world.Handler(Own, Tokens(_ => throw new InvalidOperationException("unknown")), ManageCredentials)
                .GetDetailsAsync(Caller, world.GlobalServiceId))!.IsConnected, "A failing resolution shows not connected.");
            Assert.IsTrue((await world.Handler(Own, View, "Sysadmin").GetDetailsAsync(Caller, world.GlobalServiceId))!.IsConnected,
                "A sysadmin sees whether anybody is connected.");
        }

        private static Func<string, TranslatedTokenResponse?> Tokens(Func<string, TranslatedTokenResponse?> tokens) => tokens;

        private static ExternalOAuthServiceViewModel Rename(int id, string name) => new()
        {
            OAuthServiceId = id, UniqueConnectionName = name,
            AuthenticationType = ExternalServiceAuthenticationType.OAuthClientCredentialsFlow
        };

        /// <summary>
        /// Zwei Mandanten mit je einem Dienst, dazu ein globaler; der eigene und der fremde Dienst tragen je einen
        /// Token-Parameter, der globale hat einen Login je Mandant.
        /// </summary>
        private sealed class World
        {
            private readonly string databaseName;

            private World(string databaseName) => this.databaseName = databaseName;

            public int OwnTenantId { get; private set; }
            public int ForeignTenantId { get; private set; }
            public int OwnServiceId { get; private set; }
            public int ForeignServiceId { get; private set; }
            public int GlobalServiceId { get; private set; }
            public int ForeignParameterId { get; private set; }
            public int OwnLoginId { get; private set; }
            public int ForeignLoginId { get; private set; }

            public ExternalServiceTestContext Context(string? tenant) => ExternalServiceTestContext.Build(databaseName, tenant);

            /// <summary>Ein Kontext mit den Filtern der Anwendung und angemeldetem Benutzer - so liest die Laufzeit.</summary>
            public ExternalServiceTestContext SignedInContext(string tenant) => ExternalServiceTestContext.BuildFiltered(databaseName, tenant);

            /// <summary>Ein Kontext ohne Mandantenfilter - zum Anlegen und Nachsehen, nicht fuer den Handler.</summary>
            public ExternalServiceTestContext Inspect()
            {
                var db = Context(null);
                db.ShowAllTenants = true;
                db.HideGlobals = false;
                return db;
            }

            /// <summary>Wie <see cref="Handler(string?, string[])"/>, das Repository loest Tokens ueber <paramref name="tokens"/> auf.</summary>
            public ExternalServiceTestHandler Handler(string? tenant, Func<string, TranslatedTokenResponse?> tokens, params string[] permissions)
            {
                var services = PermissionEnvironment.WithPermissions(permissions);
                var repository = (FakeSecurityRepository)services.GetService(typeof(ITVComponents.WebCoreToolkit.Security.ISecurityRepository))!;
                repository.BufferedTokens = tokens;
                return new ExternalServiceTestHandler(new Factory(this, tenant), services, repository);
            }

            public ExternalServiceTestHandler Handler(string? tenant, params string[] permissions)
            {
                var services = PermissionEnvironment.WithPermissions(permissions);
                return new ExternalServiceTestHandler(new Factory(this, tenant), services,
                    (ITVComponents.WebCoreToolkit.Security.ISecurityRepository)services.GetService(typeof(ITVComponents.WebCoreToolkit.Security.ISecurityRepository))!);
            }

            public static World Seed(string databaseName)
            {
                var world = new World(databaseName);
                using var db = world.Inspect();
                // TenantNameLower von Hand (in der Datenbank berechnet); den Dienstnamen rechnet der Testkontext beim Speichern
                var own = new Tenant { TenantName = Own, DisplayName = Own, TenantNameLower = Own };
                var foreign = new Tenant { TenantName = Foreign, DisplayName = Foreign, TenantNameLower = Foreign };
                db.Tenants.AddRange(own, foreign);
                db.SaveChanges();
                world.OwnTenantId = own.TenantId;
                world.ForeignTenantId = foreign.TenantId;

                var ownService = Service("own", own.TenantId);
                ownService.TokenParameters.Add(new ExternalOAuthServiceParameter { ParameterName = "client_id", ParameterValue = "a" });
                var foreignService = Service("foreign", foreign.TenantId);
                var foreignParameter = new ExternalOAuthServiceParameter { ParameterName = "client_id", ParameterValue = "b" };
                foreignService.TokenParameters.Add(foreignParameter);
                var globalService = Service("global", null);
                db.ExternalOAuthServices.AddRange(ownService, foreignService, globalService);
                db.SaveChanges();
                world.OwnServiceId = ownService.OAuthServiceId;
                world.ForeignServiceId = foreignService.OAuthServiceId;
                world.GlobalServiceId = globalService.OAuthServiceId;
                world.ForeignParameterId = foreignParameter.OAuthServiceParameterId;

                var ownLogin = new FlatExternalOAuthServiceTenantLogin { OAuthServiceId = globalService.OAuthServiceId, TenantId = own.TenantId, Token = "t1" };
                var foreignLogin = new FlatExternalOAuthServiceTenantLogin { OAuthServiceId = globalService.OAuthServiceId, TenantId = foreign.TenantId, Token = "t2" };
                db.ExternalOAuthServiceTenantLogins.AddRange(ownLogin, foreignLogin);
                db.SaveChanges();
                world.OwnLoginId = ownLogin.ExternalOAuthServiceTenantLoginId;
                world.ForeignLoginId = foreignLogin.ExternalOAuthServiceTenantLoginId;
                return world;
            }

            private static FlatExternalOAuthService Service(string name, int? tenantId) => new()
            {
                UniqueConnectionName = name,
                AuthorizationEndpoint = string.Empty, TokenEndpoint = "https://token.invalid", RevocationEndpoint = string.Empty,
                ClientId = "client", ClientSecret = string.Empty, Scope = string.Empty,
                Global = tenantId == null, TenantId = tenantId,
                AuthenticationType = ExternalServiceAuthenticationType.OAuthClientCredentialsFlow
            };

            /// <summary>Ein frischer Kontext je Vorgang, wie die echte Fabrik; alle teilen die benannte InMemory-Ablage.</summary>
            private sealed class Factory : IDbContextFactory<ExternalServiceTestContext>
            {
                private readonly World owner;
                private readonly string? tenant;

                public Factory(World owner, string? tenant)
                {
                    this.owner = owner;
                    this.tenant = tenant;
                }

                public ExternalServiceTestContext CreateDbContext() => owner.Context(tenant);
            }
        }
    }
}
