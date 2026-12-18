using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;
using System.Text;
using System.Threading.Tasks;
using ITVComponents.EFRepo.DbContextConfig.Impl;
using ITVComponents.EFRepo.Helpers;
using ITVComponents.EFRepo.Options;
using ITVComponents.Helpers;
using ITVComponents.Scripting.CScript.Helpers;
using ITVComponents.WebCoreToolkit.Caching;
using ITVComponents.WebCoreToolkit.Configuration;
using ITVComponents.WebCoreToolkit.Cookies;
using ITVComponents.WebCoreToolkit.EntityFramework.Caching;
using ITVComponents.WebCoreToolkit.EntityFramework.DIIntegration;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Cookies;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.GlobalFiltering;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Logging;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Options;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Security.ComponentTrust;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Settings;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.WebPlugins;
using ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.WebPlugins.Options;
using ITVComponents.WebCoreToolkit.Logging;
using ITVComponents.WebCoreToolkit.Security.ComponentTrust;
using ITVComponents.WebCoreToolkit.WebPlugins;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.Shared.Extensions
{
    public static class DependencyExtensions
    {
        /// <summary>
        /// Enables the Db Log-Adapter
        /// </summary>
        /// <param name="services">the Services-collection where to inject the DB-Navigation builder instance</param>
        /// <returns>the serviceCollection instance that was passed as argument</returns>
        public static IServiceCollection UseDbLogAdapter(this IServiceCollection services)
        {
            return services.AddScoped<ILogOutputAdapter, DbLogOutputAdapter>();
        }

        /// <summary>
        /// Activates DB-Plugins
        /// </summary>
        /// <param name="services">the services-collection where to inject the DB-Plugin Selector instance</param>
        /// <returns>the ServicesCollection instance that was passed as argument</returns>
        public static IServiceCollection UseDbPlugins<TContext>(this IServiceCollection services, int bufferDuration) where TContext : DbContext
        {
            var tff = typeof(TContext).FinalizeType(typeof(DbPluginsSelector<,,,,,,,,,>));
            services.Configure<WebPluginBufferingOptions>(n => n.BufferDuration = bufferDuration);
            return services.AddScoped(typeof(IWebPluginsSelector), tff);
        }

        /// <summary>
        /// Activates Tenant-driven-Settings
        /// </summary>
        /// <param name="services">the Services-collection where to inject the DB-Navigation builder instance</param>
        /// <returns>the serviceCollection instance that was passed as argument</returns>
        public static IServiceCollection UseTenantSettings<TContext>(this IServiceCollection services) where TContext : DbContext
        {
            var tff = typeof(TContext).FinalizeType(typeof(TenantSettingsProvider<,,,,,,,,,,>));
            // the raw rows by tenant id, for services that must know where a setting is stored (extension fields)
            services.TryAddScoped(typeof(ITenantSettingRows), typeof(TContext).FinalizeType(typeof(TenantSettingRows<,,,,,,,,,,>)));
            return services.AddScoped(typeof(IScopedSettingsProvider), tff);
        }

        // Built-in entity types behind the Security topic (open generic bases match all strategy derivations).
        private static readonly Type[] DefaultSecurityEntities =
        {
            typeof(Shared.Models.Base.Role<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.Permission<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.UserRole<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.RolePermission<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.RoleRole<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.GlobalRole<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.GlobalRolePermission<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.GRoleLRole<,,,,,,,,,,,>),
            typeof(Shared.Models.Base.TenantUser<,,,,,,,,,,,>),
            typeof(Shared.Models.TenantFeatureActivation<>),
            typeof(Shared.Models.Tenant),
            typeof(ITVComponents.WebCoreToolkit.Models.Feature),
        };

        // Built-in entity types behind the Navigation topic (security entities are added on top, see below).
        private static readonly Type[] DefaultNavigationEntities =
        {
            typeof(Shared.Models.Base.NavigationMenu<,,,,,,,,,,,,,>),
            typeof(Shared.Models.Base.TenantNavigationMenu<,,,,,,,,,,,,,>),
        };

        // Everything the plugin factory reads while resolving a plugin (see WebPluginHelper). The tenant is part of
        // it because settings are inherited along the tenant tree.
        private static readonly Type[] DefaultPluginConfigurationEntities =
        {
            typeof(ITVComponents.WebCoreToolkit.Models.WebPlugin),
            typeof(ITVComponents.WebCoreToolkit.Models.WebPluginGenericParam),
            typeof(Shared.Models.WebPluginConstant<>),
            typeof(Shared.Models.GlobalSetting),
            typeof(Shared.Models.TenantSetting<>),
            typeof(Shared.Models.Tenant),
        };

        /// <summary>
        /// Registers the EF-backed <see cref="IEntityChangeSignal"/> for the given context and seeds the
        /// built-in Security/Navigation topics in <see cref="EntitySignalOptions"/>. The signal turns the
        /// singleton entity-write-tracker into a host-neutral invalidation source for buffered permission-/
        /// navigation-data; further topics/entities can be added additively via
        /// <c>services.Configure&lt;EntitySignalOptions&gt;(...)</c>. Requires the EntityWriteTracker to be
        /// active (ActivationSettings.UseEntityTracker).
        /// </summary>
        /// <param name="services">the services-collection in which to register the signal</param>
        /// <returns>the serviceCollection instance that was passed as argument</returns>
        public static IServiceCollection UseEntityChangeSignal<TContext>(this IServiceCollection services) where TContext : DbContext
        {
            services.Configure<EntitySignalOptions<TContext>>(o =>
            {
                o.Add(EntityChangeTopics.Security, DefaultSecurityEntities);
                // Navigation reacts to its own entities AND to security changes (menu visibility depends on them).
                o.Add(EntityChangeTopics.Navigation, DefaultNavigationEntities);
                o.Add(EntityChangeTopics.Navigation, DefaultSecurityEntities);
                // Plugin buffers (ServiceProviderExtensions.GetObjectProvider) read again after such a change.
                o.Add(EntityChangeTopics.PluginConfiguration, DefaultPluginConfigurationEntities);
                // In a tenant hierarchy roles, permissions, menus and settings of a tenant reach its children.
                o.InheritsDownwards(EntityChangeTopics.Security, EntityChangeTopics.Navigation, EntityChangeTopics.PluginConfiguration);
            });

            // Routes the tenant-scoped notifications along the tenant tree (reads IAllTenantsReader).
            ITVComponents.WebCoreToolkit.Extensions.DependencyExtensions.AddTenantHierarchy(services);

            // Die Registrierung selbst ist nicht security-spezifisch und liegt deshalb im
            // EntityFramework-Paket: offen generisch (fuer JEDEN Kontext aufloesbar, sobald er einen
            // Schreib-Verfolger hat) plus den nicht-generischen Alias fuer den hier genannten Kontext, den
            // die kontext-blinden Verbraucher (Navigation, Berechtigungs-Bereich, EntityChangeRefresher)
            // benutzen. Security-spezifisch sind allein die Themen oben.
            services.AddEntityChangeSignal<TContext>();
            return services;
        }

        /// <summary>
        /// Activates Db-Driven Globalsettings
        /// </summary>
        /// <param name="services">the Services-collection where to inject the DB-Navigation builder instance</param>
        /// <returns>the serviceCollection instance that was passed as argument</returns>
        public static IServiceCollection UseDbGlobalSettings(this IServiceCollection services)
        {
            return services.AddScoped<IGlobalSettingsProvider, GlobalSettingsProvider>();
        }

        /// <summary>
        /// Configures methods for the used SecurityContext that must be implemented db-specific
        /// </summary>
        /// <param name="services">the services where the Configuration is injected into</param>
        /// <param name="contextType">the context-type to configure</param>
        /// <param name="options">a callback identifying the options that need to be injected</param>
        /// <returns>the serviceCollection instance that was passed as argument</returns>
        public static IServiceCollection ConfigureMethods(this IServiceCollection services, Type contextType,
            Action<IContextModelBuilderOptions> options)
        {
            var method = LambdaHelper.GetMethodInfo(() => ConfigureMethods<DbContext>(services, options))
                .GetGenericMethodDefinition();
            method = method.MakeGenericMethod(contextType);
            return (IServiceCollection)method.Invoke(null, new object[] { services, options });
        }


        /// <summary>
        /// Configures methods for the used SecurityContext that must be implemented db-specific
        /// </summary>
        /// <typeparam name="TContext">the context-type to configure</typeparam>
        /// <param name="services">the services where the Configuration is injected into</param>
        /// <param name="options">a callback identifying the options that need to be injected</param>
        /// <returns>the serviceCollection instance that was passed as argument</returns>
        public static IServiceCollection ConfigureMethods<TContext>(this IServiceCollection services, Action<IContextModelBuilderOptions> options)
        {
            return services.Configure<DbContextModelBuilderOptions<TContext>>(o =>
            {
                options(o);
            });
        }

        public static IServiceCollection ConfigureCustomTenantSecuritySchema<TContext>(this IServiceCollection services, string customSchema) where TContext : DbContext
        {
            services.Configure<DbContextModelBuilderOptions<TContext>>(o =>
            {
                o.AddCustomConfigurator(new SchemaRedirect(customSchema));
            });

            return services;
        }

        public static IServiceCollection ConfigureGlobalFilters<TContext>(this IServiceCollection services)
        {
            var contextArguments = typeof(TContext).GetSecurityContextArguments();
            var mth = GlobalFilterBuilder.GetConfigureMethod(contextArguments);
            mth.Invoke(null, new[] { services });
            return services;
        }

        public static IServiceCollection ConfigureDefaultContextUserProvider<TContext>(this IServiceCollection services) 
            where TContext : DbContext, IUserAwareContext
        {
            services.AddScoped<ICurrentUserProvider<TContext>, UserAwareContextUserProvider<TContext>>();
            return services;
        }

        public static IServiceCollection ConfigureCustomTenantSecuritySchema(this IServiceCollection services, Type contextType, string customSchema)
        {
            var method = LambdaHelper.GetMethodInfo(() => ConfigureCustomTenantSecuritySchema<DbContext>(services, ""))
                .GetGenericMethodDefinition();
            method = method.MakeGenericMethod(contextType);
            return (IServiceCollection)method.Invoke(null, new object[] { services, customSchema });
        }

        public static IServiceCollection ConfigureGlobalFilters(this IServiceCollection services, Type contextType)
        {
            var method = LambdaHelper.GetMethodInfo(() => ConfigureGlobalFilters<DbContext>(services))
                .GetGenericMethodDefinition();
            method = method.MakeGenericMethod(contextType);
            return (IServiceCollection)method.Invoke(null, new object[] { services });
        }

        public static IServiceCollection ConfigureDefaultContextUserProvider(this IServiceCollection services,
            Type contextType)
        {
            var method = LambdaHelper.GetMethodInfo(() => ConfigureDefaultContextUserProvider<DummyUserAwareDbContext>(services))
                .GetGenericMethodDefinition();
            method = method.MakeGenericMethod(contextType);
            return (IServiceCollection)method.Invoke(null, new object[] { services });
        }

        public static IServiceCollection UseServerCookies(this IServiceCollection services,
            Action<ServerCookieOptions> configure)
        {
            // Server-Cookie-Inhalte je Container puffern; der Dienst selbst ist scoped.
            services.TryAddSingleton<ServerCookieBuffer>();
            services.AddScoped<ICookieService, DbCookieService>();
            if (configure != null)
            {
                services.Configure<ServerCookieOptions>(configure);
            }

            return services;
        }

        public static IServiceCollection UseDefaultSecurityAccessProvider(this IServiceCollection services)
        {
            return services.AddScoped<ISecurityAccessProvider, DbSecurityAccessProvider>();
        }
    }
}
