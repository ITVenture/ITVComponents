using System.Collections.Generic;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// Switches of the tenant settings page. Filled from the <c>TenantSettings</c> section of the AdminViews
    /// WebPart and, in code, through <see cref="SettingsModuleExtensions.ConfigureTenantSettings"/> /
    /// <see cref="SettingsModuleExtensions.DisableSettingsModule"/>.
    /// </summary>
    public class TenantSettingsOptions
    {
        /// <summary>
        /// When true, the page <c>/TenantSettings</c> shows the registered sections and the former standalone
        /// routes of those sections redirect to it. When false, the sections stay reachable on their own routes only.
        /// </summary>
        public bool Activate { get; set; }

        /// <summary>
        /// Sections hidden from the page, by <see cref="SettingsModuleDescriptor.Key"/>. An entry ending in
        /// <c>.*</c> hides every key below that prefix (<c>payments.*</c> hides <c>payments.account</c>). A hidden
        /// section is not redirected to, so its own route keeps working. Entries matching no registered key are
        /// reported as a warning at start.
        /// </summary>
        public List<string> DisabledModules { get; set; } = new();

        /// <summary>
        /// Sections that are off by default (<see cref="SettingsModuleDescriptor.OptIn"/>) and shall show, by key or
        /// <c>prefix.*</c> pattern. Has no effect on other sections; an entry in <see cref="DisabledModules"/> wins.
        /// Entries matching no opt-in section are reported as a warning at start.
        /// </summary>
        public List<string> EnabledModules { get; set; } = new();
    }
}
