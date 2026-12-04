using System;
using System.Linq;
using ITVComponents.WebCoreToolkit.Extensions;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// Decides whether the current user may see a settings section. Scoped (per circuit/request). Replaceable,
    /// e.g. by tests.
    /// </summary>
    public interface ISettingsModuleAccess
    {
        /// <summary>Whether the current user holds the section's permissions and its features are active.</summary>
        bool CanSee(SettingsModuleDescriptor module);
    }

    /// <summary>
    /// The rule of <c>SecureView</c>: ANY of the permissions and ANY of the features, empty means no restriction.
    /// </summary>
    internal sealed class SettingsModuleAccess : ISettingsModuleAccess
    {
        private readonly IServiceProvider services;

        public SettingsModuleAccess(IServiceProvider services)
        {
            this.services = services;
        }

        public bool CanSee(SettingsModuleDescriptor module)
        {
            var permissions = Split(module.RequiredPermissions);
            var features = Split(module.RequiredFeatures);
            return (permissions.Length == 0 || services.VerifyUserPermissions(permissions))
                   && (features.Length == 0 || services.VerifyActivatedFeatures(features, out _));
        }

        private static string[] Split(string? list)
            => (list ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
