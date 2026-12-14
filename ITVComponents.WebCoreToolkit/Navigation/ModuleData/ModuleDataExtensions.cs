using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Backplane;
using ITVComponents.WebCoreToolkit.Caching;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData.Impl;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ITVComponents.WebCoreToolkit.Navigation.ModuleData
{
    /// <summary>
    /// Publishing and wiring of <see cref="ModuleDataChange"/>s.
    /// </summary>
    public static class ModuleDataExtensions
    {
        /// <summary>
        /// Registers the in-process <see cref="IModuleDataNotifier"/> and the tenant tree it routes with.
        /// Called by <c>UseNavigator</c>; <c>TryAdd</c>, so calling it again does no harm.
        /// </summary>
        /// <param name="services">the service collection</param>
        /// <returns>the same service collection</returns>
        public static IServiceCollection AddModuleDataNotifications(this IServiceCollection services)
        {
            services.TryAddSingleton<IModuleDataNotifier, ModuleDataNotifier>();
            services.TryAddSingleton<ITenantHierarchy, Security.Impl.TenantHierarchy>();
            return services;
        }

        /// <summary>
        /// Carries module data changes to the other instances of the application over the host's
        /// <see cref="IChangeBackplane"/> (which must be registered as a singleton). Replaces the in-process
        /// notifier, so call it in addition to <c>UseNavigator</c> - the order does not matter.
        /// </summary>
        /// <param name="services">the service collection</param>
        /// <returns>the same service collection</returns>
        public static IServiceCollection AddModuleDataBackplane(this IServiceCollection services)
        {
            services.AddModuleDataNotifications();
            services.TryAddSingleton<BackplaneNode>();
            services.Replace(ServiceDescriptor.Singleton<IModuleDataNotifier, BackplaneModuleDataNotifier>());
            return services;
        }

        /// <summary>
        /// Says that the data behind a module changed: every circuit of the tenant recounts the module's menu
        /// number, a page showing the module can reload its list, and - with the MVC views registered - the
        /// <c>ModuleData</c> notification goes out to the browsers of the tenant. The Blazor counterpart of
        /// <c>NotifyDataChangeAsync</c>.
        /// </summary>
        /// <param name="services">the services of the caller</param>
        /// <param name="moduleUrl">the module url as stored in the menu (e.g. <c>/Calendar/Bookings</c>)</param>
        /// <param name="tenantName">the tenant whose data changed; null for every tenant</param>
        /// <param name="requiredPermissions">the permissions a receiver needs, or null</param>
        /// <param name="listName">the list on the module page that should reload itself, or null</param>
        /// <param name="escalateUpwards">true to also notify the tenant's ancestors - for a parent that sees its
        /// children's data (e.g. counts across the tree). The caller knows the tenant, so walking up from it is
        /// cheap; nobody has to listen downwards for it.</param>
        /// <param name="roleName">the role a receiver needs (MVC hub routing), or null</param>
        /// <param name="origin">the publisher (<see cref="ModuleDataOrigins"/>) - a bridge skips what it published itself</param>
        public static void NotifyModuleDataChanged(this IServiceProvider services, string moduleUrl, string tenantName,
            string[] requiredPermissions = null, string listName = null, bool escalateUpwards = false,
            string roleName = null, string origin = null)
        {
            var notifier = services.GetService<IModuleDataNotifier>();
            if (notifier == null)
            {
                LogEnvironment.LogEvent($"Module data change for '{moduleUrl}' was not published: no IModuleDataNotifier is registered (UseNavigator / AddModuleDataNotifications).",
                    LogSeverity.Warning);
                return;
            }

            var tenants = ResolveTenants(services.GetService<ITenantHierarchy>(), tenantName, escalateUpwards, moduleUrl);
            notifier.Publish(new ModuleDataChange(moduleUrl, tenants, requiredPermissions, roleName, listName, origin));
        }

        /// <summary>
        /// Recounts the menu numbers of the given modules whenever an entity of <paramref name="topic"/> is written
        /// in <typeparamref name="TContext"/> - without a call at every place that writes. The topic is configured
        /// as usual via <see cref="EntitySignalOptions{TContext}"/>; the context needs the entity write tracker. With
        /// a tenant-aware tracker only the tenants of the written rows are notified, otherwise every tenant.
        /// </summary>
        /// <typeparam name="TContext">the context whose writes trigger the recount</typeparam>
        /// <param name="services">the service collection</param>
        /// <param name="topic">the topic whose changes concern the modules</param>
        /// <param name="moduleUrls">the module urls whose numbers depend on it</param>
        /// <param name="escalateUpwards">true to also notify the ancestors of the written rows' tenants</param>
        /// <returns>the same service collection</returns>
        public static IServiceCollection AddNavigationCounterRefresh<TContext>(this IServiceCollection services,
            string topic, string[] moduleUrls, bool escalateUpwards = false)
        {
            if (string.IsNullOrEmpty(topic) || moduleUrls == null || moduleUrls.Length == 0)
            {
                throw new ArgumentException("A topic and at least one module url are required.");
            }

            services.AddModuleDataNotifications();
            services.AddSingleton<IHostedService>(sp => new ModuleDataSignalBridge<TContext>(sp, topic, moduleUrls, escalateUpwards));
            return services;
        }

        /// <summary>
        /// The tenant ids a change goes to: the tenant, plus its ancestors when escalated; null (every tenant) when
        /// no tenant is given or it cannot be identified - never "nobody".
        /// </summary>
        /// <param name="hierarchy">the tenant tree, or null</param>
        /// <param name="tenantName">the tenant whose data changed, or null</param>
        /// <param name="escalateUpwards">true to add the tenant's ancestors</param>
        /// <param name="moduleUrl">the module, for the log</param>
        /// <returns>the tenant ids, or null for every tenant</returns>
        public static IReadOnlyCollection<int> ResolveTenants(ITenantHierarchy hierarchy, string tenantName, bool escalateUpwards, string moduleUrl)
        {
            if (string.IsNullOrEmpty(tenantName))
            {
                return null;
            }

            var id = hierarchy?.IdOf(tenantName);
            if (id == null)
            {
                LogEnvironment.LogEvent($"Module data change for '{moduleUrl}': tenant '{tenantName}' is unknown{(hierarchy == null ? " (no tenant hierarchy registered)" : string.Empty)} - notifying every tenant.",
                    LogSeverity.Warning);
                return null;
            }

            return EscalateUpwards(hierarchy, new[] { id.Value }, escalateUpwards);
        }

        /// <summary>
        /// Adds the ancestors of the given tenants when requested.
        /// </summary>
        /// <param name="hierarchy">the tenant tree, or null (then nothing is added)</param>
        /// <param name="tenantIds">the tenants, or null for every tenant</param>
        /// <param name="escalateUpwards">true to add the ancestors</param>
        /// <returns>the tenants, with their ancestors when requested</returns>
        public static IReadOnlyCollection<int> EscalateUpwards(ITenantHierarchy hierarchy, IReadOnlyCollection<int> tenantIds, bool escalateUpwards)
        {
            if (tenantIds == null || !escalateUpwards || hierarchy == null)
            {
                return tenantIds;
            }

            var result = new HashSet<int>(tenantIds);
            foreach (var id in tenantIds)
            {
                result.UnionWith(hierarchy.AncestorsOf(id));
            }

            return result.ToArray();
        }
    }
}
