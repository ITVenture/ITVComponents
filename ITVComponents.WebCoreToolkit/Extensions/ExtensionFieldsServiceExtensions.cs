using System;
using ITVComponents.WebCoreToolkit.ExtensionFields;
using ITVComponents.WebCoreToolkit.ExtensionFields.Impl;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ITVComponents.WebCoreToolkit.Extensions
{
    /// <summary>
    /// Registers extension fields: entities with a JSON column of values whose fields each tenant defines.
    /// </summary>
    public static class ExtensionFieldsServiceExtensions
    {
        /// <summary>
        /// Registers <see cref="IExtensionFieldDefinitionStore"/> and <see cref="IExtensionFieldCatalog"/> and the entities
        /// configured in <paramref name="configure"/>. May be called several times (by several modules); the entities add up.
        /// </summary>
        /// <remarks>
        /// Needs the tenant settings of TenantSecurity (<c>UseTenantSettings&lt;TContext&gt;</c>, it brings
        /// <see cref="ITVComponents.WebCoreToolkit.Configuration.ITenantSettingRows"/>) and an <c>IAllTenantsReader</c> for the
        /// tenant tree. In queries the values are read with <c>ITVComponents.EFRepo.ExtensionFields.ExtensionFieldFunctions</c>,
        /// which the DbContext registers with <c>modelBuilder.UseExtensionFieldFunctions(Database.ProviderName)</c>.
        /// </remarks>
        /// <param name="services">the services</param>
        /// <param name="configure">registers the entities, e.g. <c>o =&gt; o.Entity&lt;Customer&gt;(c =&gt; c.CustomFields, "MyApp.CustomerFields", "MyApp.Settings.Write")</c></param>
        /// <returns>the services</returns>
        public static IServiceCollection AddExtensionFields(this IServiceCollection services, Action<ExtensionFieldsOptions> configure = null)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddOptions<ExtensionFieldsOptions>();
            if (configure != null)
            {
                services.Configure(configure);
            }

            services.AddTenantHierarchy();
            services.TryAddScoped<IExtensionFieldContext, ToolkitExtensionFieldContext>();
            services.TryAddScoped<IExtensionFieldDefinitionStore, ExtensionFieldDefinitionStore>();
            services.TryAddScoped<IExtensionFieldCatalog, ExtensionFieldCatalog>();
            return services;
        }
    }
}
