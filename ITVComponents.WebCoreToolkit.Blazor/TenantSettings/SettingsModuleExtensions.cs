using System;
using System.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// Registration of the tenant settings sections and switches.
    /// </summary>
    public static class SettingsModuleExtensions
    {
        /// <summary>Route of the tenant settings page, relative to the base href.</summary>
        public const string PageRoute = "TenantSettings";

        /// <summary>Relative link to one section of the tenant settings page.</summary>
        /// <param name="key">the section key</param>
        public static string SectionLink(string key) => $"{PageRoute}/{Uri.EscapeDataString(key)}";

        /// <summary>
        /// Registers a component as a section (tab) of the tenant settings page. Call it from the module's own
        /// registration, next to the services the component injects. Registering costs nothing when the page is
        /// not active. Registering the same component under the same key again is ignored; a different component
        /// under a known key is reported as a duplicate.
        /// </summary>
        /// <typeparam name="TComponent">the component shown as the content of the tab</typeparam>
        /// <param name="services">the service collection</param>
        /// <param name="configure">sets at least <see cref="SettingsModuleDescriptor.Key"/> and a title</param>
        /// <returns>the service collection for chaining</returns>
        /// <exception cref="ArgumentException">the key is empty or contains other characters than letters,
        /// digits, '.', '-' and '_'</exception>
        public static IServiceCollection RegisterSettingsModule<TComponent>(this IServiceCollection services,
            Action<SettingsModuleDescriptor> configure)
            where TComponent : IComponent
        {
            ArgumentNullException.ThrowIfNull(configure);
            var descriptor = new SettingsModuleDescriptor(typeof(TComponent));
            configure(descriptor);
            descriptor.Key = descriptor.Key?.Trim() ?? string.Empty;
            if (!IsValidKey(descriptor.Key))
            {
                throw new ArgumentException(
                    $"Settings module {typeof(TComponent).FullName} has an invalid key '{descriptor.Key}': letters, digits, '.', '-' and '_' only, not empty, not ending in '.'.",
                    nameof(configure));
            }

            // The same component under the same key from a second registration path (e.g. two view sets that both
            // bring a shared section) is one section, not a conflict. A different component under the key stays a
            // conflict and is reported by the registry.
            var alreadyThere = services.Any(d => d.ServiceType == typeof(SettingsModuleDescriptor)
                                                 && d.ImplementationInstance is SettingsModuleDescriptor existing
                                                 && existing.ComponentType == descriptor.ComponentType
                                                 && existing.Key.Equals(descriptor.Key, StringComparison.OrdinalIgnoreCase));
            if (!alreadyThere)
            {
                services.AddSingleton(descriptor);
            }

            return services.AddTenantSettingsRegistry();
        }

        /// <summary>
        /// Hides a section from the tenant settings page, the code variant of
        /// <see cref="TenantSettingsOptions.DisabledModules"/>. Accepts a key or a <c>prefix.*</c> pattern.
        /// </summary>
        /// <param name="services">the service collection</param>
        /// <param name="keyOrPattern">the key, or a pattern ending in <c>.*</c></param>
        /// <returns>the service collection for chaining</returns>
        public static IServiceCollection DisableSettingsModule(this IServiceCollection services, string keyOrPattern)
            => services.ConfigureTenantSettings(o => o.DisabledModules.Add(keyOrPattern));

        /// <summary>
        /// Shows a section that is off by default (<see cref="SettingsModuleDescriptor.OptIn"/>), the code variant of
        /// <see cref="TenantSettingsOptions.EnabledModules"/>. Accepts a key or a <c>prefix.*</c> pattern.
        /// </summary>
        /// <param name="services">the service collection</param>
        /// <param name="keyOrPattern">the key, or a pattern ending in <c>.*</c></param>
        /// <returns>the service collection for chaining</returns>
        public static IServiceCollection EnableSettingsModule(this IServiceCollection services, string keyOrPattern)
            => services.ConfigureTenantSettings(o => o.EnabledModules.Add(keyOrPattern));

        /// <summary>
        /// Places a section at <paramref name="order"/>, overriding the order its module registered; the code variant
        /// of <see cref="TenantSettingsOptions.ModuleOrder"/>.
        /// </summary>
        /// <param name="services">the service collection</param>
        /// <param name="key">the section key</param>
        /// <param name="order">the position; lower comes first</param>
        /// <returns>the service collection for chaining</returns>
        public static IServiceCollection OrderSettingsModule(this IServiceCollection services, string key, int order)
            => services.ConfigureTenantSettings(o => o.ModuleOrder[key] = order);

        /// <summary>
        /// Changes the <see cref="TenantSettingsOptions"/>. The AdminViews WebPart uses it for its
        /// <c>TenantSettings</c> section; several calls add up.
        /// </summary>
        /// <param name="services">the service collection</param>
        /// <param name="configure">the change</param>
        /// <returns>the service collection for chaining</returns>
        public static IServiceCollection ConfigureTenantSettings(this IServiceCollection services, Action<TenantSettingsOptions> configure)
        {
            services.Configure(configure);
            return services.AddTenantSettingsRegistry();
        }

        /// <summary>
        /// Registers the registry, the access check and the start check once. Called by every method above; a
        /// host does not need to call it itself.
        /// </summary>
        /// <param name="services">the service collection</param>
        /// <returns>the service collection for chaining</returns>
        public static IServiceCollection AddTenantSettingsRegistry(this IServiceCollection services)
        {
            services.AddOptions<TenantSettingsOptions>();
            services.TryAddSingleton<ISettingsModuleRegistry, SettingsModuleRegistry>();
            services.TryAddScoped<ISettingsModuleAccess, SettingsModuleAccess>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SettingsModuleRegistrationCheck>());
            return services;
        }

        internal static bool IsValidKey(string key)
            => key.Length != 0
               && !key.EndsWith('.')
               && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }
}
