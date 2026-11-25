using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text.RegularExpressions;
using Castle.Core.Logging;
using ITVComponents.Formatting;
using ITVComponents.Helpers;
using ITVComponents.Json;
using ITVComponents.Logging;
using ITVComponents.Scripting.CScript.Core;
using ITVComponents.Scripting.CScript.Helpers;
using ITVComponents.Security;
using ITVComponents.TypeConversion;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.DependencyInjection;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Extensions;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.ExternalOAuthServices;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.ExternalOAuthServices.Model;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Helpers;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Helpers.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models.Base;
using ITVComponents.WebCoreToolkit.Helpers;
using ITVComponents.WebCoreToolkit.Models;
using ITVComponents.WebCoreToolkit.Models.ExternalServiceConnect;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.Internal;
using Microsoft.Extensions.Logging;
using CustomUserProperty = ITVComponents.WebCoreToolkit.Models.CustomUserProperty;
using Feature = ITVComponents.WebCoreToolkit.Models.Feature;
using ILogger = Microsoft.Extensions.Logging.ILogger;
using Permission = ITVComponents.WebCoreToolkit.Models.Permission;
using Role = ITVComponents.WebCoreToolkit.Models.Role;
using User = ITVComponents.WebCoreToolkit.Models.User;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Security
{
    public abstract class DbSecurityRepository<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> : ISecurityRepository
        where TRole : Role<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TPermission : Permission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TUserRole : UserRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TRolePermission : RolePermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TTenantUser: TenantUser<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TNavigationMenu : NavigationMenu<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation>
        where TTenantNavigation : TenantNavigationMenu<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation>
        where TQuery : DiagnosticsQuery<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery>
        where TTenantQuery : TenantDiagnosticsQuery<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery>
        where TQueryParameter : DiagnosticsQueryParameter<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery>
        where TWidget : DashboardWidget<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>
        where TWidgetParam : DashboardParam<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>
        where TWidgetLocalization : DashboardWidgetLocalization<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>
        where TUserWidget : UserWidget<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization>
        where TUserProperty : CustomUserProperty<TUserId, TUser>, new()
        where TAssetTemplate : AssetTemplate<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>
        where TAssetTemplatePath : AssetTemplatePath<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>
        where TAssetTemplateGrant : AssetTemplateGrant<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>
        where TAssetTemplateFeature : AssetTemplateFeature<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature>
        where TSharedAsset : SharedAsset<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter>
        where TSharedAssetUserFilter : SharedAssetUserFilter<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter>
        where TSharedAssetTenantFilter : SharedAssetTenantFilter<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter>
        where TAppPermission : AppPermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppTemplate>
        where TAppPermissionSet : AppPermissionSet<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppTemplate>
        where TClientAppTemplate : ClientAppTemplate<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppTemplate>
        where TClientAppPermission : ClientAppPermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppPermission, TClientApp, TClientAppAccess, TClientAppTemplate>
        where TClientApp : ClientApp<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppPermission, TClientApp, TClientAppAccess, TClientAppTemplate>
        where TClientAppAccess : ClientAppAccess<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TAppPermission, TAppPermissionSet, TClientAppPermission, TClientApp, TClientAppAccess, TClientAppTemplate>
        where TUser : class
        where TTenant : Tenant
        where TWebPlugin : WebPlugin<TTenant, TWebPlugin, TWebPluginGenericParameter>
        where TWebPluginConstant : WebPluginConstant<TTenant>
        where TWebPluginGenericParameter : WebPluginGenericParameter<TTenant, TWebPlugin, TWebPluginGenericParameter>
        where TSequence : Sequence<TTenant>
        where TTenantSetting : TenantSetting<TTenant>
        where TTenantFeatureActivation : TenantFeatureActivation<TTenant>
        where TRoleRole : RoleRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TTrustConfig : BaseTenantContextSecurityTrustConfig<TTrustConfig>, new()
        where TGlobalRole : GlobalRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TGlobalRolePermission : GlobalRolePermission<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TGRoleLRole : GRoleLRole<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole>
        where TExternalOAuthService : ExternalOAuthService<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>
        where TExternalOAuthServiceState : ExternalOAuthServiceState<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>, new()
        where TExternalOAuthServiceTenantLogin : ExternalOAuthServiceTenantLogin<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>, new()
    {
        // Per-operation factory for the security context (Blazor-safe: a fresh, short-lived context per call
        // instead of a shared circuit-scoped one). Each public operation leases ONE context (see LeaseContext)
        // and threads it through its private helpers, so a complete load+modify+save runs on a single context.
        private readonly IToolkitContextFactory contextFactory;
        private readonly ILogger logger;

        // Per-instance memoization for IsAuthenticated. The repository is scoped together with the
        // DbContext (per circuit / per request). Without this, parallel async lifecycle callbacks
        // can each trigger an EF query against the same scoped DbContext concurrently → "A second
        // operation was started on this context" crash. See [[feedback-dbcontext-reentry]].
        private readonly ConcurrentDictionary<string, (bool Answer, DateTime StampUtc)> isAuthenticatedCache = new();
        private readonly ITVComponents.WebCoreToolkit.Caching.IEntityChangeSignal changeSignal;
        private DateTime authCacheStampUtc = DateTime.UtcNow;

        /// <summary>
        /// Wie lange eine gemerkte Antwort gilt. Kurz, und das ist der Punkt: der Puffer ist gegen die
        /// REENTRY-Stuerme oben da - parallele Blazor-Lifecycle-Callbacks, die im selben Wimpernschlag
        /// dieselbe Frage stellen. Dafuer reichen Sekunden.
        /// </summary>
        /// <remarks>
        /// Vorher galt eine Antwort, bis <see cref="changeSignal"/> etwas anderes sagte - und der ist ein
        /// OPTIONALER Konstruktor-Parameter. Wo keiner registriert ist (Hintergrunddienst, gRPC-Hub),
        /// wurde nie geraeumt, und das in beide Richtungen: ein gemerktes Nein sperrte ein frisch
        /// gekoppeltes Geraet bis zum Prozessende aus, ein gemerktes Ja liess einen WIDERRUFENEN Zugang
        /// weiterlaufen. Der zweite Fall wiegt schwerer - der Widerruf ist die einzige Handhabe gegen ein
        /// abhanden gekommenes Geraet. Siehe ClientAppMachineAccessTest.
        /// </remarks>
        private static readonly TimeSpan AuthCacheLifetime = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Die Uhr, an der der Puffer haengt. Ueberschreibbar, damit ein Test das ABLAUFEN pruefen kann,
        /// ohne Sekunden zu verschlafen - und damit er zugleich pruefen kann, dass innerhalb der Frist
        /// noch gepuffert wird. Beides zusammen ist die eigentliche Zusicherung.
        /// </summary>
        protected virtual TimeProvider Clock => TimeProvider.System;

        protected DbSecurityRepository(IToolkitContextFactory contextFactory,
            ILogger logger, ITVComponents.WebCoreToolkit.Caching.IEntityChangeSignal changeSignal = null)
        {
            this.contextFactory = contextFactory;
            this.logger = logger;
            this.changeSignal = changeSignal;
        }

        /// <summary>
        /// Leases a fresh per-operation security context for the duration of a single operation:
        /// <c>using var lease = LeaseContext(); var securityContext = lease.Context;</c>. The leased context is
        /// disposed when the lease is disposed.
        /// </summary>
        private IContextLease<ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>> LeaseContext()
            => contextFactory.Lease<ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();

        /// <summary>
        /// Gets or sets the UniqueName of this Plugin
        /// </summary>
        public string UniqueName { get; set; }

        /// <summary>
        /// Gets a list of users in the current application
        /// </summary>
        public virtual ICollection<User> Users
        {
            get
            {
                using var lease = LeaseContext();
                var securityContext = lease.Context;
                using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext,
                    ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
                return (from u in securityContext.Users.ToList()
                    select SelectUser(u)).ToList();
            }
        }

        /// <summary>
        /// Gets a list of Roles that can be granted to users in the current application
        /// </summary>
        public virtual ICollection<Role> Roles
        {
            get
            {
                using var lease = LeaseContext();
                var securityContext = lease.Context;
                using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
                return (from r in securityContext.SecurityRoles select r).ToList<Role>();
            }
        }

        /// <summary>
        /// Gets a collection of defined Permissions in the current application
        /// </summary>
        public virtual ICollection<Permission> Permissions
        {
            get
            {
                using var lease = LeaseContext();
                var securityContext = lease.Context;
                using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
                return (from p in securityContext.Permissions select p).ToList<Permission>();
            }
        }

        /// <summary>
        /// Bootstrap helper: ensures the requested permissions exist (created as global permissions when missing)
        /// and — when a target global role is configured — grants them to that role. Each distinct name is handled
        /// at most once per process (claim-based dedup), so this stays cheap on the authorization hot-path. The
        /// write goes through a freshly leased per-operation context, so it never collides with concurrent reads on
        /// the circuit/request-scoped context; the entity-write-tracker raises the security change-signal, so the
        /// new grants take effect within the live session.
        /// </summary>
        public void EnsureRequestedPermissions(string[] permissionNames, AutoPermissionsOptions options)
        {
            if (options is not { Enabled: true } || permissionNames == null || permissionNames.Length == 0)
            {
                return;
            }

            // Called off the hot-path by the batching registrar with an already-deduped set; the create/grant is
            // additionally idempotent against the database (existence + already-granted checks below).
            var pending = permissionNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (pending.Length == 0)
            {
                return;
            }

            var grantRoleName = options.GrantToGlobalRole;
            try
            {
                using var lease = LeaseContext();
                var securityContext = lease.Context;
                using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext,
                    ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));

                TGlobalRole grantRole = null;
                if (!string.IsNullOrEmpty(grantRoleName))
                {
                    grantRole = securityContext.GlobalRoles.FirstOrDefault(r => r.RoleName == grantRoleName);
                    if (grantRole == null)
                    {
                        logger.LogWarning(
                            "Auto-permission-registration: configured global role '{role}' was not found; requested permissions are created without a grant.",
                            grantRoleName);
                    }
                }

                bool dirty = false;
                foreach (var name in pending)
                {
                    var permission = securityContext.Permissions.FirstOrDefault(p => p.TenantId == null && p.PermissionName == name);
                    if (permission == null)
                    {
                        permission = Activator.CreateInstance<TPermission>();
                        permission.PermissionName = name;
                        permission.Description = "Auto-registered on first request";
                        permission.TenantId = null;
                        securityContext.Permissions.Add(permission);
                        dirty = true;
                        logger.LogInformation("Auto-registered permission '{permission}'.", name);
                    }

                    if (grantRole != null)
                    {
                        // For an existing permission, skip if the grant is already present. A freshly added permission
                        // has no id yet, so it cannot have a grant; let EF resolve both FKs through the navigations.
                        bool alreadyGranted = permission.PermissionId != 0 &&
                            securityContext.GlobalRolePermissions.Any(g => g.GlobalRoleId == grantRole.GlobalRoleId && g.PermissionId == permission.PermissionId);
                        if (!alreadyGranted)
                        {
                            var grant = Activator.CreateInstance<TGlobalRolePermission>();
                            grant.GlobalRole = grantRole;
                            grant.Permission = permission;
                            securityContext.GlobalRolePermissions.Add(grant);
                            dirty = true;
                        }
                    }
                }

                if (dirty)
                {
                    // Fail-fast, tracking-suppressed and idempotent: never stalls the render hot-path on lock/schema
                    // contention and never storms every circuit with a redundant permission re-resolve. See guard.
                    AutoPermissionWriteGuard.SaveIdempotent(securityContext as DbContext, logger,
                        options.WriteCommandTimeoutSeconds);
                }
            }
            catch (Exception e)
            {
                // Surface the failure so the batching registrar releases these names and re-enqueues them on a
                // later request (a duplicate-key race is already absorbed as success inside the write-guard, so it
                // never reaches here). Swallowing here would instead mark the batch permanently handled and, with
                // the fail-fast write timeout, leave a contended permission un-registered until a process restart.
                logger.LogWarning(e, "Auto-permission-registration write failed; the batch will be retried on a later request.");
                throw;
            }
        }

        /// <summary>
        /// Gets the names of the global roles the given user effectively holds in the current tenant scope,
        /// reached via the user's tenant-roles' <c>PermittedGlobalRoles</c> mapping. Mirrors the global-role branch
        /// of <see cref="GetPermissions(string[],string)"/>; see <see cref="ISecurityRepository.GetGlobalRoles"/>.
        /// </summary>

        /// <summary>
        /// Die Rechte, die die Buendel der Anwendungen dieser Zugaenge zusammen ergeben.
        /// </summary>
        /// <remarks>
        /// An EINER Stelle formuliert, weil sie in beiden <c>GetPermissions</c>-Fassungen und dort je
        /// zweimal gebraucht wird - einmal als Deckel fuer die Delegation, einmal als das ganze Recht
        /// einer Maschine.
        /// </remarks>
        /// <summary>
        /// Protokolliert einen leeren Rechte-Treffer so, dass die URSACHE erkennbar bleibt.
        /// </summary>
        /// <remarks>
        /// "Keine Rechte gefunden" hat zwei voellig verschiedene Ursachen, die sich in den Daten gleich
        /// anfuehlen und im Protokoll bisher beide gar nicht auftauchten:
        /// <list type="bullet">
        /// <item>Es war <b>kein Anwendungs-Label</b> dabei - die Identitaet wurde als BENUTZER aufgeloest.
        /// Ein Geraet, dessen Anmeldeweg den Zugangs-Anspruch nicht setzt, landet genau hier und geht
        /// rechtelos wieder heraus.</item>
        /// <item>Das Label war da, der Zugang also gefunden - aber es haengen <b>keine Buendel</b> daran.</item>
        /// </list>
        /// Ohne diese Unterscheidung beginnt die Fehlersuche bei den Daten, und die stimmen im ersten Fall
        /// alle. Genau so ist ein Fehlerbericht entstanden, dessen Suche die halbe Datenbank durchlaufen
        /// hat, bevor der Verdacht ueberhaupt auf die Ansprueche fiel.
        /// </remarks>
        /// <param name="userLabels">die Bezeichner, mit denen aufgeloest wurde</param>
        /// <param name="isUser">true, wenn als Benutzer aufgeloest wurde - also kein Anwendungs-Label dabei war</param>
        private void LogEmptyPermissionResolution(string[] userLabels, bool isUser)
        {
            if (isUser)
            {
                logger?.LogDebug(
                    "No permissions resolved for [{Labels}]: the identity was read as a USER, because none of the labels carried a client-app access claim ({ClaimType}). An application that authenticates without that claim ends up here - and without a single permission.",
                    string.Join(", ", userLabels), ITVComponents.WebCoreToolkit.ClaimTypes.ClientAppAccess);
            }
            else
            {
                logger?.LogDebug(
                    "No permissions resolved for [{Labels}]: the identity was read as a CLIENT-APP, so the access itself was found - but no permission sets are attached to it, or the attached sets carry no permissions.",
                    string.Join(", ", userLabels));
            }
        }

        /// <summary>
        /// Protokolliert, dass die Anmelde-Pruefung mangels Mandant gar nicht stattgefunden hat.
        /// </summary>
        /// <remarks>
        /// Ohne Mandant gibt <c>IsAuthenticated</c> <b>false</b> zurueck, ohne einen einzigen Zugang
        /// anzusehen - und das sah frueher genauso aus wie "der Zugang gilt nicht". Zwei voellig
        /// verschiedene Zustaende mit derselben (stummen) Antwort.
        /// <para>
        /// <b>Woher der Mandant kommt:</b> aus <c>IPermissionScope.PermissionPrefix</c>. Fuer einen
        /// Browser-Aufruf ist das ueblicherweise das Mandantensegment der Route; fuer eine <b>Maschine</b>
        /// gibt es das nicht, dort traegt ihn allein der Anspruch
        /// <c>ClaimTypes.FixedUserScope</c>. Ein Endpunkt ohne Mandantensegment - gRPC, Minimal-API -
        /// haengt also vollstaendig an diesem Anspruch, und wenn die Aufloesung ihn nicht sieht, endet
        /// hier jede Anfrage rechtelos.
        /// </para>
        /// </remarks>
        /// <param name="userLabels">die Bezeichner, mit denen geprueft wurde</param>
        /// <param name="forScope">der ausdruecklich angefragte Mandant, oder null fuer den aktuellen</param>
        private void LogNoTenantForAuthCheck(string[] userLabels, string forScope)
        {
            logger?.LogWarning(
                "No tenant could be resolved{ForScope}, so the access check for [{Labels}] was never performed and returns false - this is NOT the same as an invalid access. The tenant comes from IPermissionScope.PermissionPrefix: a route segment for browser requests, and the {ClaimType} claim for machines. Endpoints without a tenant segment (gRPC, minimal API) depend on that claim alone.",
                string.IsNullOrEmpty(forScope) ? "" : $" for the requested scope '{forScope}'",
                string.Join(", ", userLabels ?? []),
                ITVComponents.WebCoreToolkit.ClaimTypes.FixedUserScope);
        }

        private static string[] AppSetPermissions(IQueryable<TClientAppAccess> accesses)
            => accesses.SelectMany(n => n.ClientApp.AppPermissions)
                .SelectMany(n => n.PermissionSet.Permissions)
                .Select(n => n.Permission.PermissionName)
                .Distinct()
                .ToArray();

        public virtual string[] GetGlobalRoles(string[] userLabels, string userAuthenticationType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            if (securityContext.CurrentTenantId == null)
            {
                // No current tenant scope -> no tenant-role-derived global roles to resolve. Degrade gracefully
                // (the optimistic fast-path simply does not apply) rather than dereferencing a null tenant id.
                return Array.Empty<string>();
            }

            IQueryable<TUser> tenantUsers;
            if (userLabels.All(n => !Regex.IsMatch(n, Global.AppUserKeyPattern)))
            {
                tenantUsers = securityContext.TenantUsers.Where(tu => tu.TenantId == securityContext.CurrentTenantId.Value).Select(u => u.User);
            }
            else
            {
                // ACHTUNG, gilt fuer alle ACHT Vorkommen dieses Musters in dieser Datei: die Bezeichner werden
                // HIER kleingeschrieben, und die Abfrage unten vergleicht gegen Label.ToLower(). Die bequeme
                // Fassung Contains(wert, StringComparer.OrdinalIgnoreCase) kann EF Core NICHT uebersetzen - es
                // versucht dann, den Ausdruck als Parameter auszuwerten, und der Interpreter scheitert auf
                // .NET 10 an der params-ReadOnlySpan-Gestalt. Die Meldung nennt weder Contains noch die Tabelle,
                // und der InMemory-Provider wertet client-seitig aus - kein Test dagegen findet das je.
                var filteredLabels = (from ul in userLabels
                    where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                    select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                // Der Mandant haengt an der APP, nicht am Benutzer: seit TenantUserId optional ist,
                // faehrt der Umweg ueber den Benutzer bei einem Maschinenzugang ins Leere.
                var appUsers = securityContext.ClientAppAccesses
                    .Where(n => n.ClientApp.TenantId == securityContext.CurrentTenantId.Value && n.RevokedUtc == null && (n.ExpiresUtc == null || n.ExpiresUtc > DateTime.UtcNow) && n.ClientApp.Enabled)
                    .Where(au => filteredLabels.Contains(au.Label.ToLower()));
                // Nur Delegationen bringen Rollen mit - eine Maschine haengt an keinem Benutzer.
                tenantUsers = appUsers.Where(n => n.TenantUserId != null).Select(n => n.TenantUser.User);
            }

            var roles = from tr in tenantUsers.Where(UserFilter(userLabels, userAuthenticationType))
                    .Join(securityContext.TenantUsers, UserId, tr => tr.UserId, (tu, tt) => tt)
                join ur in securityContext.TenantUserRoles on tr.TenantUserId equals ur.TenantUserId.Value
                join r in securityContext.SecurityRoles on new { RoleId = ur.RoleId.Value, tr.TenantId } equals new { r.RoleId, r.TenantId }
                select r;
            return roles.SelectMany(n => n.PermittedGlobalRoles.Select(pgr => pgr.GlobalRole.RoleName)).Distinct().ToArray();
        }

        /// <summary>
        /// Gets an enumeration of Roles that are assigned to the given user
        /// </summary>
        /// <param name="user">the user for which to get the roles</param>
        /// <returns>an enumerable of all the user-roles</returns>
        public virtual IEnumerable<Role> GetRoles(User user)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            return (from r in AllRoles(securityContext.Users.First(UserFilter(user))) select r.Role).ToArray();
        }

        public IEnumerable<Role> GetRolesWithPermissions(IEnumerable<string> requiredPermissions,
            string permissionScope)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = false }));

            return (from a in (from t in securityContext.SecurityRoles.Where(r =>
                                r.Tenant.TenantNameLower == (permissionScope ?? "").ToLower())
                            select new
                            {
                                PermissionMap = t.RolePermissions.Select(n =>
                                    new { t.RoleName, Permission = n.Permission.PermissionName })
                            })
                        .SelectMany(i => i.PermissionMap).AsEnumerable()
                    join p in requiredPermissions on a.Permission equals p
                    select a.RoleName).Distinct().Select(n => new Role{RoleName = n}).ToArray();
        }

        /// <summary>
        /// Gets an enumeration of CustomUserProperties for the given user
        /// </summary>
        /// <param name="user">the user for which to get the custom properties</param>
        /// <returns>an enumerable of all the custom user-properties for this user</returns>
        public virtual IEnumerable<CustomUserProperty> GetCustomProperties(User user, CustomUserPropertyType propertyType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            return (from p in UserProps(securityContext.Users.First(UserFilter(user))) where p.PropertyType == propertyType select p).ToArray();

        }

        /// <summary>
        /// Gets the string representation of the given property. This is only supported in 1:1 user environments
        /// </summary>
        /// <param name="user">the user for which go get the property</param>
        /// <param name="propertyName">the name of the desired property</param>
        /// <param name="propertyType">the expected property-type</param>
        /// <returns>the string representation of the requested property</returns>
        public string GetCustomProperty(User user, string propertyName, CustomUserPropertyType propertyType)
        {
            string retVal = null;
            var tmp = GetCustomProperties(user, propertyType).FirstOrDefault(n => n.PropertyName == propertyName);
            if (tmp != null)
            {
                retVal = tmp.Value;
            }

            return retVal;
        }

        /// <summary>
        /// Gets the string representation of the given property. This is only supported in 1:1 user environments
        /// </summary>
        /// <param name="user">the user for which go get the property</param>
        /// <param name="propertyName">the name of the desired property</param>
        /// <param name="propertyType">the expected property-type</param>
        /// <returns>the string representation of the requested property</returns>
        public T GetCustomProperty<T>(User user, string propertyName, CustomUserPropertyType propertyType)
        {
            T retVal = default(T);
            var tmpVal = GetCustomProperty(user, propertyName, propertyType);
            if (!string.IsNullOrEmpty(tmpVal))
            {
                if (propertyType == CustomUserPropertyType.Claim || propertyType == CustomUserPropertyType.Literal)
                {
                    if (TypeConverter.TryConvert(tmpVal, typeof(T), out var result))
                    {
                        retVal = (T)result;
                    }
                }
                else
                {
                    retVal = JsonHelper.FromJsonString<T>(tmpVal, SerializationTypingMode.StaticTyping);
                }
            }

            return retVal;
        }

        public bool SetCustomProperty(User user, string propertyName, CustomUserPropertyType propertyType, string value)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            var dbuser = securityContext.Users.First(UserFilter(user));
            var prop = securityContext.UserProperties.FirstOrDefault(n =>
                n.PropertyName == propertyName && n.User == dbuser && n.PropertyType == propertyType);
            if (prop == null && !string.IsNullOrEmpty(value))
            {
                prop = new TUserProperty
                {
                    PropertyType = propertyType,
                    PropertyName = propertyName,
                    User = dbuser
                };

                securityContext.UserProperties.Add(prop);
            }
            else if (prop != null && string.IsNullOrEmpty(value))
            {
                securityContext.UserProperties.Remove(prop);
                prop = null;
            }

            if (prop != null)
            {
                prop.Value = value;
            }

            securityContext.SaveChanges();
            return true;
        }

        public bool SetCustomProperty<T>(User user, string propertyName, CustomUserPropertyType propertyType, T value)
        {
            string stringVal = null;
            if (propertyType == CustomUserPropertyType.Claim || propertyType == CustomUserPropertyType.Literal)
            {
                stringVal = value?.ToString();
            }
            else if (value != null)
            {
                stringVal = JsonHelper.ToJson(value, SerializationTypingMode.StaticTyping, null);
            }

            return SetCustomProperty(user, propertyName, propertyType, stringVal);
        }

        public virtual bool IsAuthenticated(string[] userLabels, string userAuthenticationType)
        {
            InvalidateAuthCacheIfStale();
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            var t = securityContext.CurrentTenantId;
            var cacheKey = BuildAuthCacheKey(userLabels, userAuthenticationType, t, scope: null);
            return CachedAuth(cacheKey, () => IsAuthenticatedCore(userLabels, userAuthenticationType, t, securityContext));
        }

        /// <summary>
        /// Beantwortet die Frage aus dem Puffer, solange die gemerkte Antwort juenger als
        /// <see cref="AuthCacheLifetime"/> ist - sonst wird sie neu geholt und der Eintrag ersetzt.
        /// </summary>
        private bool CachedAuth(string cacheKey, Func<bool> resolve)
        {
            var now = Clock.GetUtcNow().UtcDateTime;
            if (isAuthenticatedCache.TryGetValue(cacheKey, out var hit) && now - hit.StampUtc < AuthCacheLifetime)
            {
                return hit.Answer;
            }

            var answer = resolve();
            isAuthenticatedCache[cacheKey] = (answer, now);
            return answer;
        }

        /// <summary>
        /// Clears the per-instance IsAuthenticated memoization when a security-relevant entity changed since
        /// the cache was last filled, so revoked/granted access takes effect within a live circuit. No-op when
        /// no change-signal is registered (EntityWriteTracker inactive) - that case is covered by
        /// <see cref="AuthCacheLifetime"/>, which expires every entry on its own.
        /// </summary>
        private void InvalidateAuthCacheIfStale()
        {
            if (changeSignal != null &&
                changeSignal.GetLastChange(ITVComponents.WebCoreToolkit.Caching.EntityChangeTopics.Security) > authCacheStampUtc)
            {
                isAuthenticatedCache.Clear();
                authCacheStampUtc = Clock.GetUtcNow().UtcDateTime;
            }
        }

        private bool IsAuthenticatedCore(string[] userLabels, string userAuthenticationType, int? t, ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> securityContext)
        {
            if (t == null)
            {
                LogNoTenantForAuthCheck(userLabels, null);
            }
            else
            {
                var ti = t.Value;
                IQueryable<TUser> tenantUsers;
                if (userLabels.All(n => !Regex.IsMatch(n, Global.AppUserKeyPattern)))
                {
                    tenantUsers = securityContext.TenantUsers.Where(tu => tu.TenantId == ti).Select(u => u.User);
                }
                else
                {
                    var filteredLabels = (from ul in userLabels
                        where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                        select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                    var appUsers = securityContext.ClientAppAccesses
                        .Where(n => n.ClientApp.TenantId == ti && n.RevokedUtc == null && (n.ExpiresUtc == null || n.ExpiresUtc > DateTime.UtcNow) && n.ClientApp.Enabled)
                        .Where(au => filteredLabels.Contains(au.Label.ToLower()));
                    // Ein Maschinenzugang IST die Identitaet - es gibt keinen Benutzer, gegen den man
                    // pruefen koennte, und der Zugang selbst ist bereits auf Gueltigkeit geprueft.
                    if (appUsers.Any(n => n.TenantUserId == null))
                    {
                        return true;
                    }

                    tenantUsers = appUsers.Where(n => n.TenantUserId != null).Select(n => n.TenantUser.User);
                }

                return tenantUsers.Any(UserFilter(userLabels, userAuthenticationType));
            }

            return false;
        }

        public bool IsAuthenticated(string[] userLabels, string forScope, string userAuthenticationType)
        {
            InvalidateAuthCacheIfStale();
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            var cacheKey = BuildAuthCacheKey(userLabels, userAuthenticationType, tenantId: null, scope: forScope);
            return CachedAuth(cacheKey, () => IsAuthenticatedScopedCore(userLabels, forScope, userAuthenticationType, securityContext));
        }

        private bool IsAuthenticatedScopedCore(string[] userLabels, string forScope, string userAuthenticationType, ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> securityContext)
        {
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = false }));
            var t = securityContext.Tenants.FirstOrDefault(n => n.TenantNameLower == (forScope ?? "").ToLower())?.TenantId;
            if (t == null)
            {
                LogNoTenantForAuthCheck(userLabels, forScope);
            }
            else
            {
                var ti = t.Value;
                IQueryable<TUser> tenantUsers;
                if (userLabels.All(n => !Regex.IsMatch(n, Global.AppUserKeyPattern)))
                {
                    tenantUsers = securityContext.TenantUsers.Where(tu => tu.TenantId == ti).Select(u => u.User);
                }
                else
                {
                    var filteredLabels = (from ul in userLabels
                        where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                        select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                    var appUsers = securityContext.ClientAppAccesses
                        .Where(n => n.ClientApp.TenantId == ti && n.RevokedUtc == null && (n.ExpiresUtc == null || n.ExpiresUtc > DateTime.UtcNow) && n.ClientApp.Enabled)
                        .Where(au => filteredLabels.Contains(au.Label.ToLower()));
                    // Ein Maschinenzugang IST die Identitaet - es gibt keinen Benutzer, gegen den man
                    // pruefen koennte, und der Zugang selbst ist bereits auf Gueltigkeit geprueft.
                    if (appUsers.Any(n => n.TenantUserId == null))
                    {
                        return true;
                    }

                    tenantUsers = appUsers.Where(n => n.TenantUserId != null).Select(n => n.TenantUser.User);
                }

                return tenantUsers.Any(UserFilter(userLabels, userAuthenticationType));
            }

            return false;
        }

        private static string BuildAuthCacheKey(string[] userLabels, string userAuthenticationType, int? tenantId, string scope)
        {
            var labels = userLabels is null || userLabels.Length == 0 ? "-" : string.Join("", userLabels);
            return $"{labels}{userAuthenticationType ?? "-"}{tenantId?.ToString() ?? "-"}{scope ?? "-"}";
        }

        /// <summary>
        /// Gets an enumeration of CustomUserProperties for a set of user-labels that is appropriate for the given user
        /// </summary>
        /// <param name="userLabels">the labels that describe the current user</param>
        /// <param name="userAuthenticationType">the authentication-type that was used to authenticate current user</param>
        /// <returns>an enumerable of all the custom user-properties for this user</returns>
        public virtual IEnumerable<CustomUserProperty> GetCustomProperties(string[] userLabels, string userAuthenticationType, CustomUserPropertyType propertyType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            IQueryable<TUser> tenantUsers;
            if (userLabels.All(n => string.IsNullOrEmpty(n) || !Regex.IsMatch(n, Global.AppUserKeyPattern)))
            {
                tenantUsers = securityContext.Users;  //securityContext.TenantUsers.Select(u => u.User);
            }
            else
            {
                var filteredLabels = (from ul in userLabels
                    where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                    select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                // Ein Maschinenzugang hat keinen Benutzer und damit auch keine Benutzereigenschaften.
                tenantUsers = securityContext.ClientAppAccesses
                    .Where(au => filteredLabels.Contains(au.Label.ToLower()))
                    .Where(n => n.TenantUserId != null)
                    .Select(n => n.TenantUser.User);
            }
            return (from u in tenantUsers.Where(UserFilter(userLabels,userAuthenticationType))
                    .Join(securityContext.UserProperties, UserId, p => p.UserId, (tu,tp) => tp)
                    where u.PropertyType == propertyType
                select u).ToArray();
        }

        public virtual IEnumerable<T> GetUserIds<T>(string[] userLabels, string userAuthenticationType)
        {
            if (typeof(T) != typeof(TUserId))
            {
                throw new InvalidOperationException($"Expected Type was: {typeof(T)}");
            }

            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            IQueryable<TUser> tenantUsers;
            if (userLabels.All(n => string.IsNullOrEmpty(n) || !Regex.IsMatch(n, Global.AppUserKeyPattern)))
            {
                tenantUsers = securityContext.TenantUsers.Select(u => u.User);
            }
            else
            {
                var filteredLabels = (from ul in userLabels
                    where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                    select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                // Ein Maschinenzugang hat keine Benutzer-Id - er IST kein Benutzer.
                tenantUsers = securityContext.ClientAppAccesses
                    .Where(au => filteredLabels.Contains(au.Label.ToLower()))
                    .Where(n => n.TenantUserId != null)
                    .Select(n => n.TenantUser.User);
            }

            return tenantUsers.Where(UserFilter(userLabels, userAuthenticationType)).Select(UserId).Cast<T>().ToArray();
        }

        public virtual T GetUserId<T>(string[] userLabels, string userAuthenticationType)
        {
            var tmp = GetUserIds<T>(userLabels, userAuthenticationType).ToArray();
            if (tmp.Length != 1)
            {
                throw new InvalidOperationException("Use GetUserIds in Environment with User-Mappings!");
            }

            return tmp[0];
        }

        /// <summary>
        /// Gets an enumeration of CustomUserProperties for a set of user-labels that is appropriate for the given user
        /// </summary>
        /// <param name="originalClaims">the claims that were originally attached to the current identity</param>
        /// <param name="userAuthenticationType">the authentication-type that was used to authenticate current user</param>
        /// <returns>an enumerable of all the custom user-properties for this user</returns>
        public virtual IEnumerable<ClaimData> GetCustomProperties(ClaimData[] originalClaims,
            string userAuthenticationType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            var typeClaims = securityContext.AuthenticationClaimMappings.Where(n =>
                n.AuthenticationType.AuthenticationTypeName == userAuthenticationType).ToArray();
            var claimMapRaw = new Dictionary<string, ClaimData[]>(from t in originalClaims group t by t.Type into g select new KeyValuePair<string, ClaimData[]>(g.Key,g.ToArray()));
            var claimMap = new ClaimMap(claimMapRaw);
            var preMapped = from t in originalClaims
                join i in typeClaims on t.Type equals i.IncomingClaimName
                select new
                {
                    Original = new ClaimMapRoot
                    {
                        Value = t.Value,
                        Issuer = t.Issuer,
                        OriginalIssuer = t.OriginalIssuer,
                        Type = t.Type,
                        ValueType = t.ValueType,
                        ClaimMap = claimMap
                    },
                    Map = i
                };
            return (from t in preMapped where string.IsNullOrEmpty(t.Map.Condition) || ExpressionParser.Parse(t.Map.Condition, t.Original) is bool and true
                   select TryGetClaim(t.Map,t.Original)).Where(n => n is { Length: > 0 }).SelectMany(n => n).Where(n => n != null);
        }

        /// <summary>
        /// Gets an enumeration of Permissions that are assigned to the given user through its roles
        /// </summary>
        /// <param name="user">the user for which to get the permissions</param>
        /// <returns>an enumerable of permissions for the given user</returns>
        public virtual IEnumerable<Permission> GetPermissions(User user)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext,
                ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            var tmpRr = (from r in AllRoles(securityContext.Users.First(UserFilter(user)))
                select new
                {
                    rp = r.Role.RolePermissions,
                    grp = r.Role.PermittedGlobalRoles.SelectMany(gpr => gpr.GlobalRole.RolePermissions)
                }).ToArray();
            var preRet = tmpRr
                .SelectMany(rp => rp.rp).Select(p => new Permission
                {
                    //PermissionName = $"{(!p.Permission.IsGlobal?p.Tenant.TenantName:"")}{p.Permission.PermissionName}"
                    PermissionName = p.Permission.PermissionName
                }).Union(tmpRr.SelectMany(grp => grp.grp).Select(p => new Permission
                {
                    //PermissionName = $"{(!p.Permission.IsGlobal?p.Tenant.TenantName:"")}{p.Permission.PermissionName}"
                    PermissionName = p.Permission.PermissionName
                })).Distinct();

            var rett = preRet.ToArray();
            return rett;
        }

        /// <summary>
        /// Gets an enumeration of Permissions for a set of user-labels that is appropriate for the given user
        /// </summary>
        /// <param name="userLabels">the labels that describe the current user</param>
        /// <param name="userAuthenticationType">the authentication-type that was used to authenticate current user</param>
        /// <returns>an enumerable of permissions for the given user-labels</returns>
        public virtual IEnumerable<Permission> GetPermissions(string[] userLabels, string userAuthenticationType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            IQueryable<TUser> tenantUsers;
            string[] preFilteredPerms = null;
            string[] machinePerms = null;
            // Festgehalten statt inline geprueft: der leere Treffer unten muss sagen koennen, WELCHER der
            // beiden Wege gelaufen ist - das ist die Information, die die Fehlersuche abkuerzt.
            var isUser = userLabels.All(n => !Regex.IsMatch(n, Global.AppUserKeyPattern));
            var currentTenantId = securityContext.RequireCurrentTenantId(securityContext.CurrentTenantName, "Resolving the permissions of the current user");
            if (isUser)
            {
                tenantUsers = securityContext.TenantUsers.Where(tu => tu.TenantId == currentTenantId).Select(u => u.User);
            }
            else
            {
                var filteredLabels = (from ul in userLabels
                    where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                    select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                // BUGFIX: der Deckel wurde frueher ueber ALLE Zugaenge des Mandanten gebildet, nicht
                // ueber die gesuchten - App A hob damit den Deckel fuer App B. Der Label-Filter gehoert
                // VOR die Buendel-Aufloesung.
                var appUsers = securityContext.ClientAppAccesses
                    .Where(n => n.ClientApp.TenantId == currentTenantId && n.RevokedUtc == null && (n.ExpiresUtc == null || n.ExpiresUtc > DateTime.UtcNow) && n.ClientApp.Enabled)
                    .Where(au => filteredLabels.Contains(au.Label.ToLower()));
                machinePerms = AppSetPermissions(appUsers.Where(n => n.TenantUserId == null));
                preFilteredPerms = AppSetPermissions(appUsers.Where(n => n.TenantUserId != null));
                tenantUsers = appUsers.Where(n => n.TenantUserId != null).Select(n => n.TenantUser.User);
            }

            var permRaw = (from tr in tenantUsers.Where(UserFilter(userLabels, userAuthenticationType))
                    .Join(securityContext.TenantUsers, UserId, tr => tr.UserId, (tu, tt) => tt)
                join ur in securityContext.TenantUserRoles /*.Where(n => n.TenantUserId != null && n.RoleId != null)*/
                    on tr.TenantUserId equals ur.TenantUserId.Value
                join r in securityContext.SecurityRoles.Include(n => n.RolePermissions).ThenInclude(rp => rp.Permission)
                    .Include(n => n.PermittedGlobalRoles).ThenInclude(grp => grp.GlobalRole)
                    .ThenInclude(gr => gr.RolePermissions)
                    .ThenInclude(grp => grp.Permission) on new { RoleId = ur.RoleId.Value, tr.TenantId } equals new
                    { r.RoleId, r.TenantId }
                //join rp in securityContext.RolePermissions/*.Where(n => n.RoleId != null)*/ on new {r.RoleId, r.TenantId} equals new {RoleId=rp.RoleId, rp.TenantId}
                //join rt in securityContext.Tenants on rp.TenantId equals rt.TenantId
                /*join p in securityContext.Permissions on rp.PermissionId equals p.PermissionId
                select new Permission
                {
                    //PermissionName = p.PermissionName != rt.TenantName?$"{(!p.IsGlobal?rt.TenantName:"")}{p.PermissionName}":p.PermissionName
                    PermissionName = p.PermissionName
                }*/
                select r);
            var qLoc = permRaw.SelectMany(n => n.RolePermissions.Select(rp => new Permission
            {
                PermissionName = rp.Permission.PermissionName
            }));
            var qGlob = permRaw.SelectMany(n => n.PermittedGlobalRoles.SelectMany(gr => gr.GlobalRole.RolePermissions))
                .Select(gp => new Permission
                {
                    PermissionName = gp.Permission.PermissionName
                });
            var permRaw2 = qLoc.Union(qGlob).Distinct();
            var permRawArr = permRaw2.ToArray();
            if (preFilteredPerms != null)
            {
                // Delegation: die Rechte des Benutzers, gedeckelt durch die Buendel seiner App.
                permRawArr = (from t in permRawArr join p in preFilteredPerms on t.PermissionName equals p select t)
                    .ToArray();
            }

            if (machinePerms is { Length: > 0 })
            {
                // Maschine: die Buendel der App gelten DIREKT - kein Benutzer, kein Schnitt. Ein
                // Kassenterminal hat keine Rollen, aus denen sich etwas schneiden liesse.
                permRawArr = permRawArr
                    .Concat(machinePerms.Select(n => new Permission { PermissionName = n }))
                    .GroupBy(n => n.PermissionName)
                    .Select(g => g.First())
                    .ToArray();
            }

            if (permRawArr.Length == 0)
            {
                LogEmptyPermissionResolution(userLabels, isUser);
            }

            return permRawArr;
        }

        public IEnumerable<Permission> GetPermissions(string[] userLabels, string forScope, string userAuthenticationType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = false }));
            IQueryable<TUser> tenantUsers;
            string[] preFilteredPerms = null;
            string[] machinePerms = null;
            // Festgehalten statt inline geprueft: der leere Treffer unten muss sagen koennen, WELCHER der
            // beiden Wege gelaufen ist - das ist die Information, die die Fehlersuche abkuerzt.
            var isUser = userLabels.All(n => !Regex.IsMatch(n, Global.AppUserKeyPattern));
            if (isUser)
            {
                tenantUsers = securityContext.TenantUsers.Where(tu => tu.Tenant.TenantNameLower == (forScope ?? "").ToLower()).Select(u => u.User);
            }
            else
            {
                var filteredLabels = (from ul in userLabels
                                      where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                                      select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                // Siehe oben: Label-Filter VOR die Buendel-Aufloesung, Mandant ueber die App.
                var appUsers = securityContext.ClientAppAccesses
                    .Where(n => n.ClientApp.Tenant.TenantNameLower == (forScope ?? "").ToLower() && n.RevokedUtc == null && (n.ExpiresUtc == null || n.ExpiresUtc > DateTime.UtcNow) && n.ClientApp.Enabled)
                    .Where(au => filteredLabels.Contains(au.Label.ToLower()));
                machinePerms = AppSetPermissions(appUsers.Where(n => n.TenantUserId == null));
                preFilteredPerms = AppSetPermissions(appUsers.Where(n => n.TenantUserId != null));
                tenantUsers = appUsers.Where(n => n.TenantUserId != null).Select(n => n.TenantUser.User);
            }

            var permRaw = (from tr in tenantUsers.Where(UserFilter(userLabels, userAuthenticationType))
                    .Join(securityContext.TenantUsers, UserId, tr => tr.UserId, (tu, tt) => tt)
                join ur in securityContext.TenantUserRoles /*.Where(n => n.TenantUserId != null && n.RoleId != null)*/
                    on tr.TenantUserId equals ur.TenantUserId.Value
                join r in securityContext.SecurityRoles.Include(n => n.RolePermissions).ThenInclude(rp => rp.Permission)
                        .Include(n => n.PermittedGlobalRoles).ThenInclude(pgr => pgr.GlobalRole)
                        .ThenInclude(gr => gr.RolePermissions).ThenInclude(grp => grp.Permission)
                    on new { RoleId = ur.RoleId.Value, tr.TenantId } equals new { r.RoleId, r.TenantId }
                select r
                //join rp in securityContext.RolePermissions/*.Where(n => n.RoleId != null)*/ on new { r.RoleId, r.TenantId } equals new { RoleId = rp.RoleId, rp.TenantId }
                //join rt in securityContext.Tenants on rp.TenantId equals rt.TenantId
                //join p in securityContext.Permissions on rp.PermissionId equals p.PermissionId
                /*where tr.Tenant.TenantName == forScope
                select new Permission
                {
                    //PermissionName = p.PermissionName != rt.TenantName?$"{(!p.IsGlobal?rt.TenantName:"")}{p.PermissionName}":p.PermissionName
                    PermissionName = p.PermissionName
                }*/);//.Distinct().ToArray();
            var qLoc = permRaw.SelectMany(n => n.RolePermissions.Select(rp => new Permission
            {
                PermissionName = rp.Permission.PermissionName
            }));
            var qGlob = permRaw.SelectMany(n => n.PermittedGlobalRoles.SelectMany(gr => gr.GlobalRole.RolePermissions))
                .Select(gp => new Permission
                {
                    PermissionName = gp.Permission.PermissionName
                });
            var permRaw2 = qLoc.Union(qGlob).Distinct();
            var permRawArr = permRaw2.ToArray();
            if (preFilteredPerms != null)
            {
                // Delegation: die Rechte des Benutzers, gedeckelt durch die Buendel seiner App.
                permRawArr = (from t in permRawArr join p in preFilteredPerms on t.PermissionName equals p select t)
                    .ToArray();
            }

            if (machinePerms is { Length: > 0 })
            {
                // Maschine: die Buendel der App gelten DIREKT - kein Benutzer, kein Schnitt. Ein
                // Kassenterminal hat keine Rollen, aus denen sich etwas schneiden liesse.
                permRawArr = permRawArr
                    .Concat(machinePerms.Select(n => new Permission { PermissionName = n }))
                    .GroupBy(n => n.PermissionName)
                    .Select(g => g.First())
                    .ToArray();
            }

            if (permRawArr.Length == 0)
            {
                LogEmptyPermissionResolution(userLabels, isUser);
            }

            return permRawArr;
        }

        /// <summary>
        /// Gets an enumeration of Permissions that are assigned to the given Role
        /// </summary>
        /// <param name="role">the role for which to get the permissions</param>
        /// <returns>an enumerable of permissions for the given role</returns>
        public virtual IEnumerable<Permission> GetPermissions(Role role)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            if (role is TRole dbRole)
            {
                return (from p in dbRole.RolePermissions select p.Permission).Union(from p in dbRole.PermittedGlobalRoles.SelectMany(gr => gr.GlobalRole.RolePermissions) select p.Permission).Distinct();
            }



            return (from p in securityContext.SecurityRoles.Include(n => n.RolePermissions).ThenInclude(rp=>rp.Permission)
                .Include(n => n.PermittedGlobalRoles).ThenInclude(pgr => pgr.GlobalRole).ThenInclude(gr => gr.RolePermissions).ThenInclude(grp => grp.Permission).First(r => r.RoleName == role.RoleName).RolePermissions select new Permission
            {
                //PermissionName = $"{(!p.Permission.IsGlobal ? p.Tenant.TenantName : "")}{p.Permission.PermissionName}"
                PermissionName = p.Permission.PermissionName
            }).Distinct().ToArray();
        }

        /// <summary>
        /// Gets a value indicating whether the specified Permission-Scope exists
        /// </summary>
        /// <param name="permissionScopeName">the permissionScope to check for existence</param>
        /// <returns>a value indicating whether the specified permissionScope is valid</returns>
        public virtual bool PermissionScopeExists(string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = false, HideGlobals = false }));
            return securityContext.Tenants.Any(n => n.TenantNameLower == (permissionScopeName ?? "").ToLower());
        }

        public virtual IEnumerable<ScopeInfo> GetEligibleScopes(string[] userLabels, string authType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = false }));

            if (userLabels.Any(n => Regex.IsMatch(n, Global.AppUserKeyPattern)))
            {
                var filteredLabels = (from ul in userLabels
                    where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                    select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                // BUGFIX: filteredLabels wurde frueher berechnet und nie benutzt - JEDES App-Label
                // lieferte damit die Mandanten ALLER Zugaenge. Und der Mandant kommt jetzt von der App,
                // weil ein Maschinenzugang keinen Benutzer hat.
                return (from d in securityContext.ClientAppAccesses
                        .Where(n => filteredLabels.Contains(n.Label.ToLower()))
                        .Where(n => n.RevokedUtc == null && (n.ExpiresUtc == null || n.ExpiresUtc > DateTime.UtcNow) && n.ClientApp.Enabled)
                    orderby d.ClientApp.Tenant.DisplayName
                    select new ScopeInfo { ScopeDisplayName = d.ClientApp.Tenant.DisplayName, ScopeName = d.ClientApp.Tenant.TenantName })
                    .Distinct().ToArray();
            }

            return (from d in (from t in securityContext.Users.Where(UserFilter(userLabels, authType))
                        .Join(securityContext.TenantUsers, UserId, u => u.UserId, (tu, tt) => tt.Tenant)
                    select t).Distinct()
                orderby d.DisplayName
                select new ScopeInfo { ScopeDisplayName = d.DisplayName, ScopeName = d.TenantName }).ToArray();
        }

        /// <summary>
        /// The tenant "tree" of a flat host: every tenant the user may switch into, as a root without children.
        /// <para>
        /// Without this the interface default answered with an empty list, so a switcher built on
        /// <c>GetRootTenants</c>/<c>GetChildTenants</c> showed nothing on a flat host, and every consumer needed a
        /// second path through <see cref="GetEligibleScopes"/>. The selection is deliberately the same as there -
        /// same membership rule, same app-label branch, same order by display name - only projected with the
        /// tenant id, which <see cref="ScopeInfo"/> does not carry. Keep the two in step.
        /// </para>
        /// </summary>
        /// <param name="userLabels">the labels that describe the current user</param>
        /// <param name="userAuthenticationType">the authentication-type that was used to authenticate current user</param>
        /// <returns>the eligible tenants as roots, none with children</returns>
        public virtual IReadOnlyList<TenantTreeNode> GetRootTenants(string[] userLabels, string userAuthenticationType)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = false }));

            IQueryable<TTenant> tenants;
            if (userLabels.Any(n => Regex.IsMatch(n, Global.AppUserKeyPattern)))
            {
                var filteredLabels = (from ul in userLabels
                    where Regex.IsMatch(ul, Global.AppUserKeyPattern)
                    select Regex.Match(ul, Global.AppUserKeyPattern).Groups["appUserKey"].Value.ToLowerInvariant()).ToArray();
                tenants = securityContext.ClientAppAccesses
                    .Where(n => filteredLabels.Contains(n.Label.ToLower()))
                    .Where(n => n.RevokedUtc == null && (n.ExpiresUtc == null || n.ExpiresUtc > DateTime.UtcNow) && n.ClientApp.Enabled)
                    .Select(n => n.ClientApp.Tenant);
            }
            else
            {
                tenants = securityContext.Users.Where(UserFilter(userLabels, userAuthenticationType))
                    .Join(securityContext.TenantUsers, UserId, u => u.UserId, (tu, tt) => tt.Tenant);
            }

            return tenants
                .Select(t => new { t.TenantId, t.TenantName, t.DisplayName })
                .Distinct()
                .OrderBy(t => t.DisplayName)
                .AsEnumerable()
                .Select(t => new TenantTreeNode
                {
                    TenantId = t.TenantId,
                    ParentTenantId = null,
                    TenantName = t.TenantName,
                    DisplayName = t.DisplayName,
                    HasAccessibleChildren = false,
                    AccessMode = ScopeAccessMode.Direct,
                    CarriedRoleIds = Array.Empty<int>()
                })
                .ToArray();
        }

        /// <summary>
        /// A flat host has no tenant below another: always empty. Implemented explicitly so the answer is
        /// this repository's and not the interface default's.
        /// </summary>
        public virtual IReadOnlyList<TenantTreeNode> GetChildTenants(string[] userLabels, string userAuthenticationType, int parentTenantId, int[] carriedRoleIds)
            => Array.Empty<TenantTreeNode>();

        /// <summary>
        /// Creates a TimeZone helper object that can be used to perform calculations between localtime and utc-time for the given tenant
        /// </summary>
        /// <param name="permissionScopeName">the target permission scope</param>
        /// <returns>a helper object that performs datetime calculations</returns>
        public TimeZoneHelper GetTimeZoneHelper(string permissionScopeName)
        {
            return new TimeZoneHelper(GetTenantLocale(permissionScopeName).ResolveTimeZone());
        }

        /// <inheritdoc />
        public TenantLocale GetTenantLocale(string permissionScopeName)
        {
            using var lease = LeaseContext();
            return ReadTenantLocale(permissionScopeName, lease.Context);
        }

        /// <summary>
        /// Gets a list of activated features for a specific permission-Scope
        /// </summary>
        /// <param name="permissionScopeName">the name of the current permission-prefix selected by the current user</param>
        /// <returns>returns a list of activated features</returns>
        public virtual IEnumerable<Feature> GetFeatures(string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            IDisposable tmp = null;
            try
            {
                bool useCurrentTenant = string.IsNullOrEmpty(permissionScopeName) && securityContext.CurrentTenantId != null;
                int? tenantToUse = null;
                if (!useCurrentTenant)
                {
                    tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = true}));
                }
                else
                {
                    tenantToUse = securityContext.CurrentTenantId;
                }

                    var dt = DateTime.UtcNow;//DateTime.SpecifyKind(DateTime.UtcNow,DateTimeKind.Local);
                var raw = (from t in securityContext.Features
                    join a in securityContext.TenantFeatureActivations.Where(ta =>
                                ((!useCurrentTenant && ta.Tenant.TenantNameLower == (permissionScopeName ?? "").ToLower()) || (useCurrentTenant && ta.TenantId == tenantToUse))
                                && (ta.ActivationStart== null || ta.ActivationStart <= dt)
                                && (ta.ActivationEnd == null || ta.ActivationEnd >= dt))
                            .GroupBy(g => new {g.FeatureId, g.Tenant.TenantName})
                            .Select(n => new {n.Key.FeatureId, n.Key.TenantName})
                        on t.FeatureId equals a.FeatureId into lfaj
                    from hoj in lfaj.DefaultIfEmpty()
                    select new {T = t, A = hoj.TenantName}).ToArray();

                /*EntityQueryable<Feature> mmp = (EntityQueryable<Feature>)raw;
                logger.LogDebug(mmp.DebugView.Query);*/
                // The OR is the rule, not a convenience: Enabled on the row means "on for EVERY tenant",
                // an activation is the second, tenant-bound road to the same yes. Named so that every
                // other reader of feature entitlement is one search away - see FeatureActivationExtensions.
                return raw.Select(n => new Feature
                {
                    FeatureName = n.T.FeatureName,
                    FeatureDescription = n.T.FeatureDescription,
                    Enabled = FeatureActivationExtensions.IsFeatureEnabled(n.T.Enabled,
                        !string.IsNullOrEmpty(n.A))
                }).ToArray();
            }
            finally
            {
                tmp?.Dispose();
            }
        }

        public virtual string Decrypt(string encryptedValue, string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.DecryptForScope(encryptedValue, permissionScopeName, n => ConfigureTrustConfig(n));
        }

        public virtual byte[] Decrypt(byte[] encryptedValue, string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.DecryptForScope(encryptedValue, permissionScopeName, n => ConfigureTrustConfig(n));
        }

        public virtual byte[] Decrypt(byte[] encryptedValue, string permissionScopeName, byte[] initializationVector, byte[] salt)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.DecryptForScope(encryptedValue, permissionScopeName, initializationVector, salt, n => ConfigureTrustConfig(n));
        }

        public virtual Stream GetDecryptStream(Stream baseStream, string permissionScopeName, byte[] initializationVector, byte[] salt)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.GetDecryptStreamForScope(baseStream, permissionScopeName, initializationVector,
                salt, n => ConfigureTrustConfig(n));
        }

        public virtual Stream GetDecryptStream(Stream baseStream, string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.GetDecryptStreamForScope(baseStream, permissionScopeName, n => ConfigureTrustConfig(n));
        }

        public virtual string Encrypt(string value, string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.EncryptForScope(value, permissionScopeName, n => ConfigureTrustConfig(n));
        }

        public virtual byte[] Encrypt(byte[] value, string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.EncryptForScope(value, permissionScopeName, n => ConfigureTrustConfig(n));
        }

        public virtual byte[] Encrypt(byte[] value, string permissionScopeName, out byte[] initializationVector, out byte[] salt)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.EncryptForScope(value, permissionScopeName, out initializationVector, out salt, n => ConfigureTrustConfig(n));
        }

        public virtual Stream GetEncryptStream(Stream baseStream, string permissionScopeName, out byte[] initializationVector,
            out byte[] salt)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.GetEncryptStreamForScope(baseStream, permissionScopeName, out initializationVector,
                out salt, n => ConfigureTrustConfig(n));
        }

        public virtual Stream GetEncryptStream(Stream baseStream, string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.GetEncryptStreamForScope(baseStream, permissionScopeName, n => ConfigureTrustConfig(n));
        }

        public string EncryptJsonObject(object value, string permissionScopeName)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            return securityContext.EncryptJsonObjectForScope(value, permissionScopeName, n => ConfigureTrustConfig(n));
        }

        public Permission[] GetKnownPermissions(string permissionScope)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = false }));
            return (from p in securityContext.Permissions where p.TenantId == null || p.Tenant.TenantNameLower == (permissionScope ?? "").ToLower() select new Permission{PermissionName = p.PermissionName}).ToArray();
        }

        public ExternalServiceConnection GetExternalService(string name, bool decryptSecret = false)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            var svc= GetExternalServiceInternal(securityContext, name);
            if (svc!= null)
            {
                var retVal = ToExternalDefinition(svc, decryptSecret, securityContext);
                if (decryptSecret)
                {
                    ApplyCredentialRow(retVal, ResolveCredentialRow(securityContext, svc), securityContext);
                }

                /*if (decryptSecret && !string.IsNullOrEmpty(retVal.ClientSecret))
                {
                    if (retVal.Global)
                    {
                        retVal.ClientSecret = retVal.ClientSecret.Decrypt();
                    }
                    else
                    {
                        retVal.ClientSecret = Decrypt(retVal.ClientSecret, securityContext.CurrentTenantName);
                    }
                }*/

                return retVal;
            }

            return null;
        }

        public void PrepareExternalServiceConnect(OAuthState oAuthState)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            var state = new TExternalOAuthServiceState
            {
                TenantId = securityContext.RequireCurrentTenantId(securityContext.CurrentTenantName, $"Preparing the connect of '{oAuthState.ConnectionName}'"),
                ExpiresAt = DateTime.Now.AddMinutes(5).ToUniversalTime(),
                State = oAuthState.State,
                CodeVerifier = oAuthState.CodeVerifier,
                Used = false
            };

            var connection = GetExternalServiceInternal(securityContext, oAuthState.ConnectionName);
            if (connection != null)
            {
                state.OAuthServiceId = connection.OAuthServiceId;
                securityContext.ExternalOAuthServiceStates.Add(state);
                securityContext.SaveChanges();
            }
        }

        public OAuthState GetOAuthRequest(string connectionName, string state)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            var now = DateTime.UtcNow;
            bool switchRequired = false;

            LogEnvironment.LogDebugEvent("Looking up all services", LogSeverity.Warning);
            using var tmp = new FullSecurityAccessHelper<TTrustConfig>(securityContext,
                ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = false }));
            var bufferedState = securityContext.ExternalOAuthServiceStates.Include(n => n.Connection)
                .Include(n => n.Tenant)
                .FirstOrDefault(n =>
                    n.Connection.CalculatedUniqueServiceName == connectionName && n.State == state && !n.Used &&
                    n.ExpiresAt > now);

            if (bufferedState != null)
            {
                switchRequired = bufferedState.TenantId != securityContext.CurrentTenantId;
                bufferedState.Used = true;
                securityContext.SaveChanges();

                string explicitTenant = null;
                if (switchRequired)
                {
                    explicitTenant = bufferedState.Tenant.TenantName;
                }

                return new OAuthState
                {
                    ConnectionName = bufferedState.Connection.CalculatedUniqueServiceName,
                    ExpiresAt = bufferedState.ExpiresAt,
                    State = bufferedState.State,
                    CodeVerifier = bufferedState.CodeVerifier,
                    ScopeSwitchRequired = switchRequired,
                    ExplicitScope = explicitTenant
                };
            }

            return null;
        }

        public void StoreExternalServiceToken(string connectionName, TranslatedTokenResponse token)
        {
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            var connection = GetExternalServiceInternal(securityContext, connectionName);
            var login = securityContext.ExternalOAuthServiceTenantLogins.FirstOrDefault(n =>
                n.OAuthServiceId == connection.OAuthServiceId && n.TenantId == securityContext.CurrentTenantId);
            var encToken = new TranslatedTokenResponse()
            {
                Scope = token.Scope, AccessToken = Encrypt(token.AccessToken, securityContext.CurrentTenantName), ExpiresAt = token.ExpiresAt,
                RefreshToken = Encrypt(token.RefreshToken, securityContext.CurrentTenantName),
                TokenType = token.TokenType
            };

            if (login == null)
            {
                login = new TExternalOAuthServiceTenantLogin
                {
                    TenantId = securityContext.RequireCurrentTenantId(securityContext.CurrentTenantName, $"Storing the token of '{connectionName}'"),
                    OAuthServiceId = connection.OAuthServiceId,
                    Token = JsonHelper.ToJson(encToken,SerializationTypingMode.StaticTyping)
                };
                securityContext.ExternalOAuthServiceTenantLogins.Add(login);
            }
            else
            {
                login.Token = JsonHelper.ToJson(encToken, SerializationTypingMode.StaticTyping);
                login.Revoked = false;
            }

            securityContext.SaveChanges();
        }

        public TranslatedTokenResponse GetBufferedToken(string connectionName, bool forRevoke, bool throwIfNull, out ExternalServiceConnection connectionInfo, out Action<TranslatedTokenResponse> updateToken)
        {
            // Per-operation: this read runs on one leased context (disposed via 'using'). The returned
            // 'updateToken' delegate is invoked by the caller later and persists on its OWN fresh lease
            // (see PersistToken) — it captures only ids/values, never this context or a tracked entity, so
            // there is no long-lived/leaked context.
            using var lease = LeaseContext();
            var securityContext = lease.Context;
            var connection = GetExternalServiceInternal(securityContext, connectionName);
            if (connection != null)
            {
                connectionInfo = ToExternalDefinition(connection, true, securityContext);
                var oauthServiceId = connection.OAuthServiceId;
                // Token und Zugangsdaten kommen aus derselben Zeile: die eigene, sonst (wenn erlaubt) die der Plattform.
                var login = ResolveCredentialRow(securityContext, connection);
                ApplyCredentialRow(connectionInfo, login, securityContext);
                var ownerId = login != null ? login.TenantId : securityContext.CurrentTenantId;
                var ownerName = ownerId == null ? null : securityContext.CurrentTenantName;
                // Eine Plattform-Zeile widerruft ein Mandant nicht - sie gehoert ihm nicht.
                if (login is { Revoked: false } && (!forRevoke || login.TenantId == securityContext.CurrentTenantId))
                {
                    var tmp = JsonHelper.FromJsonString<TranslatedTokenResponse>(login.Token,
                        SerializationTypingMode.StaticTyping);
                    var token = new TranslatedTokenResponse
                    {
                        AccessToken = DecryptForOwner(tmp.AccessToken, ownerName),
                        ExpiresAt = tmp.ExpiresAt,
                        RefreshToken = DecryptForOwner(tmp.RefreshToken, ownerName),
                        Scope = tmp.Scope,
                        TokenType = tmp.TokenType
                    };

                    if (!forRevoke)
                    {
                        updateToken = newToken => PersistToken(oauthServiceId, ownerId, ownerName, newToken);
                    }
                    else
                    {
                        updateToken = _ => { };
                        login.Revoked = true;
                        login.Token = "{}";
                        securityContext.SaveChanges();
                    }

                    return token;
                }

                if (!throwIfNull)
                {
                    updateToken = newToken => PersistToken(oauthServiceId, ownerId, ownerName, newToken);

                    return null;
                }
            }

            throw new InvalidOperationException($"No appropriate Token found for {connectionName}");
        }

        /// <summary>
        /// Persists (creates or updates) the OAuth tenant-login token on its OWN fresh per-operation context.
        /// Called by the deferred <c>updateToken</c> delegate returned from <see cref="GetBufferedToken"/>; it
        /// captures only ids/values (no tracked entity or shared context), re-resolves the login by
        /// service+owner and saves atomically.
        /// </summary>
        /// <param name="ownerTenantId">the owner of the row; null = the platform row</param>
        /// <param name="ownerName">the owner's name for the key; null = the system key</param>
        private void PersistToken(int oauthServiceId, int? ownerTenantId, string ownerName, TranslatedTokenResponse newToken)
        {
            var encToken = new TranslatedTokenResponse
            {
                Scope = newToken.Scope,
                AccessToken = EncryptForOwner(newToken.AccessToken, ownerName),
                ExpiresAt = newToken.ExpiresAt,
                RefreshToken = EncryptForOwner(newToken.RefreshToken, ownerName),
                TokenType = newToken.TokenType
            };

            using var lease = LeaseContext();
            var securityContext = lease.Context;
            // Ohne Filter, mit ausdruecklichem Besitzer: eine Plattform-Zeile ist fuer den Mandantenfilter unsichtbar.
            var login = securityContext.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters().FirstOrDefault(n =>
                n.OAuthServiceId == oauthServiceId && n.TenantId == ownerTenantId);
            if (login != null)
            {
                login.Revoked = false;
                login.Token = JsonHelper.ToJson(encToken, SerializationTypingMode.StaticTyping);
            }
            else
            {
                if (ownerTenantId == null)
                {
                    // Eine Plattform-Zeile entsteht nur durch einen Admin, nie nebenbei aus einer Token-Anfrage ohne Mandant.
                    LogEnvironment.LogEvent($"The token of external service {oauthServiceId} was not stored: there is no current tenant and no existing row to store it in.", LogSeverity.Error);
                    return;
                }

                login = new TExternalOAuthServiceTenantLogin
                {
                    TenantId = ownerTenantId,
                    Revoked = false,
                    OAuthServiceId = oauthServiceId,
                    Token = JsonHelper.ToJson(encToken, SerializationTypingMode.StaticTyping)
                };

                securityContext.ExternalOAuthServiceTenantLogins.Add(login);
            }

            securityContext.SaveChanges();
        }

        /// <summary>Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.</summary>
        public void Dispose()
        {
            OnDisposed();
        }

        protected TTrustConfig ConfigureTrustConfig(TTrustConfig trustConfig,
            [CallerMemberName] string callingMethod = null)
        {
            return ConfigureTrustConfigImpl(trustConfig, callingMethod);
        }

        protected abstract User SelectUser(TUser src);

        protected abstract System.Linq.Expressions.Expression<Func<TUser, bool>> UserFilter(User user);

        protected abstract System.Linq.Expressions.Expression<Func<TUser, bool>> UserFilter(string[] userLabels, string authType);

        protected abstract IEnumerable<TUserRole> AllRoles(TUser user);

        protected abstract IEnumerable<CustomUserProperty<TUserId, TUser>> UserProps(TUser user);

        protected abstract Expression<Func<TUser, TUserId>> UserId { get;}

        protected abstract TTrustConfig ConfigureTrustConfigImpl(TTrustConfig trustConfig, string callingMethod);

        protected abstract TExternalOAuthService GetExternalServiceInternal(IBaseTenantContext<TTenant,TWebPlugin,TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> context,string name);

        private ExternalServiceConnection ToExternalDefinition(TExternalOAuthService svc, bool decryptSecret, ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> securityContext)
        {
            // Same mapping as the tree variant. The hand-written copy that stood here set neither ClientSecret nor
            // GlobalUniqueConnectionName: the redirect uri could not be built (EscapeDataString(null) throws),
            // no client_secret ever reached the token endpoint, and Basic/ApiKey/BearerToken sent an empty secret.
            // Global follows the COLUMN, because that is what decides how the secret was encrypted on save.
            var retVal = svc.ToServiceDefinition<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>();
            if (!string.IsNullOrEmpty(retVal.ClientSecret) && decryptSecret)
            {
                retVal.ClientSecret = retVal.Global
                    ? svc.ClientSecret.Decrypt()
                    : Decrypt(svc.ClientSecret, securityContext.CurrentTenantName);
            }

            if (decryptSecret)
            {
                // Geheime Token-Parameter mit demselben Schluessel wie das ClientSecret.
                retVal.DecryptTokenRequestParameters(v => retVal.Global
                    ? v.Decrypt()
                    : Decrypt(v, securityContext.CurrentTenantName));
            }

            return retVal;
        }

        /// <summary>
        /// Die Zugangsdaten-Zeile fuer einen Dienst im aktuellen Mandanten: die eigene, sonst - wenn die Definition es
        /// erlaubt - die der Plattform. Flach gibt es keine Vererbung.
        /// </summary>
        /// <returns>die Zeile, oder null (dann hat die Verbindung keine Zugangsdaten)</returns>
        private TExternalOAuthServiceTenantLogin ResolveCredentialRow(ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> securityContext, TExternalOAuthService service)
        {
            var tenantId = securityContext.CurrentTenantId;
            var serviceId = service.OAuthServiceId;
            // Ohne Filter, mit ausdruecklichem Mandanten: die Plattform-Zeile blendet der Mandantenfilter aus.
            var own = tenantId == null
                ? null
                : securityContext.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters()
                    .FirstOrDefault(n => n.OAuthServiceId == serviceId && n.TenantId == tenantId);
            // Bei festen Zugangsdaten zaehlt eine eigene Zeile ohne Zugangsdaten nicht als Treffer (Token-Puffer aus 4.x,
            // Issue External Services 01) - siehe PickCredentialRow.
            return ExternalServiceCredentials.PickCredentialRow(
                own == null ? Array.Empty<TExternalOAuthServiceTenantLogin>() : new[] { own },
                () => service.AllowPlatformCredentials
                    ? securityContext.ExternalOAuthServiceTenantLogins.IgnoreQueryFilters()
                        .FirstOrDefault(n => n.OAuthServiceId == serviceId && n.TenantId == null)
                    : null,
                service.AuthenticationType, n => n.CredentialJson,
                $"external service {serviceId} ('{service.UniqueConnectionName}') in tenant {tenantId}");
        }

        /// <summary>Legt die festen Zugangsdaten einer Zeile (falls gespeichert) auf die Verbindung.</summary>
        private void ApplyCredentialRow(ExternalServiceConnection connection, TExternalOAuthServiceTenantLogin row, ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> securityContext)
        {
            // Seit §93 nur noch die Zeile - was an der Definition stand, ist umgezogen (ExternalServiceCredentialMigration).
            var ownerName = row?.TenantId == null ? null : securityContext.CurrentTenantName;
            ExternalServiceCredentials.Assign(connection,
                ExternalServiceCredentials.Unprotect(row?.CredentialJson, v => DecryptForOwner(v, ownerName)));
        }

        /// <summary>Verschluesselt mit dem Schluessel des Besitzers einer Zeile; null = die Plattform (Systemschluessel).</summary>
        private string EncryptForOwner(string value, string ownerName)
            => string.IsNullOrEmpty(value) ? value : ownerName == null ? value.Encrypt() : Encrypt(value, ownerName);

        /// <summary>Entschluesselt mit dem Schluessel des Besitzers einer Zeile; null = die Plattform (Systemschluessel).</summary>
        private string DecryptForOwner(string value, string ownerName)
            => string.IsNullOrEmpty(value) ? value : ownerName == null ? value.Decrypt() : Decrypt(value, ownerName);

        private TenantLocale ReadTenantLocale(string permissionScopeName, ISecurityContext<TTenant, TUserId, TUser, TRole, TPermission, TUserRole, TRolePermission, TTenantUser, TRoleRole, TGlobalRole, TGlobalRolePermission, TGRoleLRole, TNavigationMenu, TTenantNavigation, TQuery, TQueryParameter, TTenantQuery, TWidget, TWidgetParam, TWidgetLocalization, TUserWidget, TUserProperty, TAssetTemplate, TAssetTemplatePath, TAssetTemplateGrant, TAssetTemplateFeature, TSharedAsset, TSharedAssetUserFilter, TSharedAssetTenantFilter, TClientAppTemplate, TAppPermission, TAppPermissionSet, TClientApp, TClientAppPermission, TClientAppAccess, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> securityContext)
        {
            // Ohne Baum: nur der Mandant selbst. Ein unbekannter Mandant wirft (First), wie bisher bei der Zeitzone.
            using (new FullSecurityAccessHelper<TTrustConfig>(securityContext, ConfigureTrustConfig(new() { ShowAllTenants = true, HideGlobals = true})))
            {
                var scope = (permissionScopeName ?? "").ToLower();
                return securityContext.Tenants.Where(n => n.TenantNameLower == scope)
                    .Select(n => new TenantLocale
                    {
                        TimeZone = n.TimeZone == "" ? null : n.TimeZone,
                        Culture = n.Culture == "" ? null : n.Culture
                    })
                    .First();
            }
        }

        /// <summary>
        /// raises the Disposed event
        /// </summary>
        protected virtual void OnDisposed()
        {
            Disposed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Estimats a claimData item from a given mapping and an original claim
        /// </summary>
        /// <param name="map">the mapping instruction for estimating a new claim</param>
        /// <param name="original">the original claim-value</param>
        /// <returns>a new claim that must be added to the currently logged on user</returns>
        private ClaimData[] TryGetClaim(AuthenticationClaimMapping map, ClaimData original)
        {
            try
            {
                if (!map.OutgoingClaimValue.StartsWith("^^#"))
                {
                    return new[]
                    {
                        MakeClaim(map,original,!string.IsNullOrEmpty(map.OutgoingClaimValue)
                            ? original.FormatText(map.OutgoingClaimValue)
                            : "")
                    };
                }

                var tmp = ExpressionParser.Parse(map.OutgoingClaimValue.Substring(3), original,
                    d => DefaultCallbacks.PrepareDefaultCallbacks(d.Scope, d.ReplSession));
                if (tmp is IEnumerable<string> tenu)
                {
                    return (from s in tenu
                        select MakeClaim(map, original, s)).ToArray();
                }
            }
            catch
            {
            }

            return null;
        }

        private ClaimData MakeClaim(AuthenticationClaimMapping map, ClaimData original, string value)
        {
            return new ClaimData
            {
                Type = original.FormatText(map.OutgoingClaimName),
                ValueType = !string.IsNullOrEmpty(map.OutgoingValueType)
                    ? original.FormatText(map.OutgoingValueType)
                    : "",
                Issuer = !string.IsNullOrEmpty(map.OutgoingIssuer)
                    ? original.FormatText(map.OutgoingIssuer)
                    : "",
                OriginalIssuer = !string.IsNullOrEmpty(map.OutgoingOriginalIssuer)
                    ? original.FormatText(map.OutgoingOriginalIssuer)
                    : "",
                Value = value
            };
        }

        /// <summary>
        /// Informs a calling class of a Disposal of this Instance
        /// </summary>
        public event EventHandler Disposed;
    }
}
