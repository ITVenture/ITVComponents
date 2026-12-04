using System.Collections.Generic;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// The sections of the tenant settings page as the host configured them: registered, de-duplicated,
    /// without the disabled ones, ordered. Does not know the user; see <see cref="ISettingsModuleAccess"/> for that.
    /// </summary>
    public interface ISettingsModuleRegistry
    {
        /// <summary>Whether the tenant settings page is switched on (<see cref="TenantSettingsOptions.Activate"/>).</summary>
        bool IsActive { get; }

        /// <summary>The enabled sections in display order.</summary>
        IReadOnlyList<SettingsModuleDescriptor> Modules { get; }

        /// <summary>The enabled section with the given key, or null when it is unknown or disabled.</summary>
        SettingsModuleDescriptor? Find(string key);

        /// <summary>Whether a section with the given key was registered at all, disabled or not.</summary>
        bool IsRegistered(string key);
    }
}
