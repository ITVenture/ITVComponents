using System;
using System.Linq;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Configuration;
using ITVComponents.WebCoreToolkit.Security.ComponentTrust;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.DependencyInjection;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Helpers.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Helpers.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.TreeModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Settings
{
    /// <summary>
    /// Tenant-capable settings-provider
    /// </summary>
    internal class TenantSettingsProvider<TTenant, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> :IScopedSettingsProvider
    where TTenant: HierarchyTenant 
    where TWebPlugin : HierarchyWebPlugin<TTenant, TWebPlugin, TWebPluginGenericParameter>
    where TWebPluginConstant : HierarchyWebPluginConstant<TTenant>
    where TWebPluginGenericParameter : HierarchyWebPluginGenericParameter<TTenant, TWebPlugin, TWebPluginGenericParameter>
    where TSequence : Sequence<TTenant>
    where TTenantSetting : HierarchyTenantSetting<TTenant>, new()
    where TTenantFeatureActivation : TenantFeatureActivation<TTenant>
    where TTrustConfig : HierarchyTenantContextSecurityTrustConfig<TTrustConfig>, new()
    where TExternalOAuthService : HierarchyExternalOAuthService<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>
    where TExternalOAuthServiceState : HierarchyExternalOAuthServiceState<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>
    where TExternalOAuthServiceTenantLogin : HierarchyExternalOAuthServiceTenantLogin<TTenant, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin>
    {
        /// <summary>
        /// Per-operation factory for the tenant-settings context (Blazor-safe: a fresh, short-lived context per call
        /// instead of a shared circuit-scoped one).
        /// </summary>
        private readonly IToolkitContextFactory contextFactory;

        /// <summary>
        /// Records why a lookup came back with nothing.
        /// </summary>
        /// <remarks>
        /// Built from an <see cref="ILoggerFactory"/> under a fixed category rather than injected as
        /// <c>ILogger&lt;TenantSettingsProvider&lt;…&gt;&gt;</c>: this type carries eleven type arguments, and the
        /// generic category name that would produce is unusable in a log-level filter.
        /// </remarks>
        private readonly ILogger logger;

        /// <summary>
        /// Raises the leased context's visibility to the current tenant's ancestors while a setting is read.
        /// </summary>
        private readonly ISecurityAccessProvider securityAccessProvider;

        /// <summary>
        /// Initializes a new instance of the TenantSettinsgProvider class
        /// </summary>
        /// <param name="contextFactory">factory yielding a fresh per-operation tenant-settings context</param>
        /// <param name="securityAccessProvider">raises the context's visibility to the parent tree while reading</param>
        /// <param name="loggerFactory">factory for the logger that explains an empty lookup</param>
        public TenantSettingsProvider(IToolkitContextFactory contextFactory, ISecurityAccessProvider securityAccessProvider, ILoggerFactory loggerFactory)
        {
            this.contextFactory = contextFactory;
            this.securityAccessProvider = securityAccessProvider;
            logger = loggerFactory?.CreateLogger(
                "ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Settings.TenantSettingsProvider");
        }

        /// <summary>
        /// Lets the leased context see the current tenant's ANCESTORS for the duration of a read.
        /// </summary>
        /// <param name="dbContext">the leased context</param>
        /// <returns>the trust scope to dispose after the read, or null when the context already sees enough</returns>
        /// <remarks>
        /// <para>
        /// Without this, inheritance cannot work at all. A fresh context starts with <c>IncludeParentTree = false</c>,
        /// and then two global filters each reduce the read to the current tenant alone: the upwards tree yields only
        /// its own row (<c>ParentLevel == 1</c>), and the settings table only the current tenant's rows. A setting
        /// stored on a parent - inheritable or not - is simply not there, and the caller sees "not configured".
        /// </para>
        /// <para>
        /// <c>ShowAllTenants</c> stays false on purpose: the reader gets its own chain upwards, never a sibling or
        /// another tree. Same scope as <c>DbPluginsSelector</c> uses for inheritable plugins.
        /// </para>
        /// </remarks>
        private IDisposable SeeParentTree(IHierarchyTenantContext<TTenant, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> dbContext)
        {
            if (!dbContext.FilterAvailable || dbContext.ShowAllTenants)
            {
                return null;
            }

            return securityAccessProvider.CreateForCaller(dbContext,
                new TTrustConfig { HideGlobals = false, IncludeParentTree = true, ShowAllTenants = false });
        }

        /// <summary>
        /// Leases a fresh per-operation tenant-settings context for the duration of a single operation.
        /// </summary>
        private IContextLease<IHierarchyTenantContext<TTenant, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>> LeaseDb()
            => contextFactory.Lease<IHierarchyTenantContext<TTenant, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig>>();

        /// <summary>
        /// Gets a Json-formatted setting with the given key
        /// </summary>
        /// <param name="key">the demanded key</param>
        /// <returns>the string-representation of the requested setting</returns>
        public string GetJsonSetting(string key)
        {
            using var lease = LeaseDb();
            var dbContext = lease.Context;
            using var trust = SeeParentTree(dbContext);
            var retVal = (from t in dbContext.UpwardsTenantTreeView
                join s in dbContext.TenantSettings on t.ParentTenantId equals s.TenantId
                where s.SettingsKey == key && s.JsonSetting && (t.ParentLevel == 1 || s.Inheritable)
                orderby t.ParentLevel
                select s).FirstOrDefault()?.SettingsValue;
            if (retVal == null)
            {
                DescribeMiss(dbContext, key, true);
            }

            return retVal;
        }

        /// <summary>
        /// Writes down WHY a settings lookup came back with nothing. The join has three inputs that can each be
        /// empty on their own - the upwards tree, the settings rows for the key, and the current tenant the tree
        /// is walked from - and from the outside all three produce the same silence, which a caller then reports
        /// as "the setting is not configured".
        /// </summary>
        /// <remarks>
        /// Deliberately only on the miss path: the counting queries are not free, and on the hit path there is
        /// nothing to explain. Both counts are taken twice, once as the caller sees them and once with
        /// <c>IgnoreQueryFilters</c>. That pair is the point of the whole method - if the row appears only in
        /// the unfiltered count, the setting exists and something is filtering it away, which is a different
        /// problem entirely from a row that is not there.
        /// </remarks>
        private void DescribeMiss(IHierarchyTenantContext<TTenant, TWebPlugin, TWebPluginConstant, TWebPluginGenericParameter, TSequence, TTenantSetting, TTenantFeatureActivation, TExternalOAuthService, TExternalOAuthServiceState, TExternalOAuthServiceTenantLogin, TTrustConfig> dbContext, string key, bool jsonSetting)
        {
            if (logger?.IsEnabled(LogLevel.Debug) != true)
            {
                return;
            }

            try
            {
                var treeRows = dbContext.UpwardsTenantTreeView.Count();
                var treeRowsUnfiltered = dbContext.UpwardsTenantTreeView.IgnoreQueryFilters().Count();
                var keyRows = dbContext.TenantSettings.Count(n => n.SettingsKey == key && n.JsonSetting == jsonSetting);
                var keyRowsUnfiltered = dbContext.TenantSettings.IgnoreQueryFilters()
                    .Count(n => n.SettingsKey == key && n.JsonSetting == jsonSetting);
                var matches = string.Join("; ", dbContext.TenantSettings.IgnoreQueryFilters()
                    .Where(n => n.SettingsKey == key)
                    .Select(n => new { n.TenantId, n.JsonSetting, n.Inheritable })
                    .Take(10).ToList()
                    .Select(n => $"TenantId={n.TenantId},Json={n.JsonSetting},Inheritable={n.Inheritable}"));

                logger.LogDebug(
                    "Tenant-setting '{SettingsKey}' (JsonSetting={JsonSetting}) resolved to nothing on the TREE provider. " +
                    "CurrentTenantId={CurrentTenantId}; UpwardsTenantTree rows={TreeRows} (unfiltered {TreeRowsUnfiltered}); " +
                    "matching TenantSettings rows={KeyRows} (unfiltered {KeyRowsUnfiltered}); rows for that key: [{Matches}]",
                    key, jsonSetting, dbContext.CurrentTenantId?.ToString() ?? "<null>",
                    treeRows, treeRowsUnfiltered, keyRows, keyRowsUnfiltered,
                    string.IsNullOrEmpty(matches) ? "none" : matches);
            }
            catch (Exception ex)
            {
                // The explanation must never be worse than the thing it explains: a caller asking for an
                // optional setting is not going to be failed because the diagnosis could not be produced.
                LogEnvironment.LogEvent(
                    $"Unable to diagnose why tenant-setting '{key}' resolved to nothing: {ex.OutlineException()}",
                    LogSeverity.Warning);
            }
        }

        /// <summary>
        /// Gets an unformatted plain setting with the given key
        /// </summary>
        /// <param name="key">the demanded key</param>
        /// <returns>the string representation of the requested setting</returns>
        public string GetLiteralSetting(string key)
        {
            using var lease = LeaseDb();
            var dbContext = lease.Context;
            using var trust = SeeParentTree(dbContext);
            var retVal = (from t in dbContext.UpwardsTenantTreeView
                join s in dbContext.TenantSettings on t.ParentTenantId equals s.TenantId
                where s.SettingsKey == key && !s.JsonSetting && (t.ParentLevel == 1 || s.Inheritable)
                    orderby t.ParentLevel
                select s).FirstOrDefault()?.SettingsValue;
            if (retVal == null)
            {
                DescribeMiss(dbContext, key, false);
            }

            return retVal;
        }

        /// <summary>
        /// Gets a Json-formatted setting with the given key
        /// </summary>
        /// <param name="key">the demanded key</param>
        /// <param name="explicitUserScope">the explicit scope under which to get the requested settings</param>
        /// <returns>the string-representation of the requested setting</returns>
        public string GetJsonSetting(string key, string explicitUserScope)
        {
            if (!string.IsNullOrEmpty(explicitUserScope))
            {
                using var lease = LeaseDb();
                var dbContext = lease.Context;
                // Same raise as for the current scope: an explicit scope naming the current tenant reads its chain
                // upwards. One naming ANOTHER tenant still yields nothing - the upwards tree stays bound to the
                // current tenant, and ShowAllTenants is not raised.
                using var trust = SeeParentTree(dbContext);
                return (from t in dbContext.UpwardsTenantTreeView.Where(n => n.OutermostLeafTenantName.ToLower() == (explicitUserScope ?? "").ToLower())
                    join s in dbContext.TenantSettings on t.ParentTenantId equals s.TenantId
                    where s.SettingsKey == key && s.JsonSetting && (t.ParentLevel == 1 || s.Inheritable)
                    orderby t.ParentLevel
                    select s).FirstOrDefault()?.SettingsValue;
            }

            return GetJsonSetting(key);
        }

        /// <summary>
        /// Gets an unformatted plain setting with the given key
        /// </summary>
        /// <param name="key">the demanded key</param>
        /// <param name="explicitUserScope">the explicit scope under which to get the requested settings</param>
        /// <returns>the string representation of the requested setting</returns>
        public string GetLiteralSetting(string key, string explicitUserScope)
        {
            if (!string.IsNullOrEmpty(explicitUserScope))
            {
                using var lease = LeaseDb();
                var dbContext = lease.Context;
                // See GetJsonSetting(key, explicitUserScope).
                using var trust = SeeParentTree(dbContext);
                return (from t in dbContext.UpwardsTenantTreeView.Where(n => n.OutermostLeafTenantName.ToLower() == (explicitUserScope ?? "").ToLower())
                    join s in dbContext.TenantSettings on t.ParentTenantId equals s.TenantId
                    where s.SettingsKey == key && !s.JsonSetting && (t.ParentLevel == 1 || s.Inheritable)
                        orderby t.ParentLevel
                    select s).FirstOrDefault()?.SettingsValue;
            }

            return GetLiteralSetting(key);
        }

        /// <inheritdoc />
        /// <remarks>
        /// <paramref name="inheritance"/> is applied to a NEW row only: <see cref="SettingInheritance.Default"/> keeps
        /// the model's default (inheritable), <see cref="SettingInheritance.NotInheritable"/> limits the row to its own
        /// tenant. An existing row keeps its flag, which may have been set in the administration or by a tenant
        /// template.
        /// </remarks>
        public void UpdateJsonSetting(string key, string explicitUserScope, string value, SettingInheritance inheritance = SettingInheritance.Default)
        {
            using var lease = LeaseDb();
            var dbContext = lease.Context;
            var tenantId = dbContext.CurrentTenantId ?? 0;
            if (!string.IsNullOrEmpty(explicitUserScope))
            {
                tenantId = dbContext.Tenants.First(n => n.TenantNameLower == (explicitUserScope ?? "").ToLower()).TenantId;
            }

            if (tenantId == 0)
            {
                throw new InvalidOperationException("A valid tenant is required for this operation!");
            }

            var original = dbContext.TenantSettings.FirstOrDefault(n =>
                n.SettingsKey == key && n.JsonSetting && n.TenantId == tenantId);
            if (original == null)
            {
                original = new TTenantSetting()
                {
                    JsonSetting = true,
                    SettingsKey = key,
                    TenantId = tenantId
                };
                // Only ever lowered: Default leaves the model's own default (inheritable) in place.
                if (inheritance == SettingInheritance.NotInheritable)
                {
                    original.Inheritable = false;
                }

                dbContext.TenantSettings.Add(original);
            }

            original.SettingsValue = value;
            dbContext.SaveChanges();
        }

        /// <inheritdoc />
        /// <remarks>
        /// <paramref name="inheritance"/> is applied to a NEW row only - see <see cref="UpdateJsonSetting"/>.
        /// </remarks>
        public void UpdateLiteralSetting(string key, string explicitUserScope, string value, SettingInheritance inheritance = SettingInheritance.Default)
        {
            using var lease = LeaseDb();
            var dbContext = lease.Context;
            var tenantId = dbContext.CurrentTenantId ?? 0;
            if (!string.IsNullOrEmpty(explicitUserScope))
            {
                tenantId = dbContext.Tenants.First(n => n.TenantNameLower == (explicitUserScope ?? "").ToLower()).TenantId;
            }

            if (tenantId == 0)
            {
                throw new InvalidOperationException("A valid tenant is required for this operation!");
            }

            var original = dbContext.TenantSettings.FirstOrDefault(n =>
                n.SettingsKey == key && !n.JsonSetting && n.TenantId == tenantId);
            if (original == null)
            {
                original = new TTenantSetting()
                {
                    JsonSetting = false,
                    SettingsKey = key,
                    TenantId = tenantId
                };
                // Only ever lowered: Default leaves the model's own default (inheritable) in place.
                if (inheritance == SettingInheritance.NotInheritable)
                {
                    original.Inheritable = false;
                }

                dbContext.TenantSettings.Add(original);
            }

            original.SettingsValue = value;
            dbContext.SaveChanges();
        }
    }
}
