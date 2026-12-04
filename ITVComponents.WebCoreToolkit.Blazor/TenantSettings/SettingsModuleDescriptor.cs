using System;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// One section (tab) of the tenant settings page, registered through
    /// <see cref="SettingsModuleExtensions.RegisterSettingsModule{TComponent}"/>. The page only knows the
    /// component type: the component injects its own services, checks its own finer rights and saves on its own.
    /// </summary>
    public sealed class SettingsModuleDescriptor
    {
        internal SettingsModuleDescriptor(Type componentType)
        {
            ComponentType = componentType;
        }

        /// <summary>The component rendered as the content of the tab.</summary>
        public Type ComponentType { get; }

        /// <summary>
        /// Stable identity of the section, e.g. <c>payments.terminals</c>. It is the path segment of the deep link
        /// (<c>/TenantSettings/{Key}</c>) and the name used in <see cref="TenantSettingsOptions.DisabledModules"/>,
        /// so it must not change once published. Letters, digits, <c>.</c>, <c>-</c> and <c>_</c> only; compared
        /// without regard to case.
        /// </summary>
        public string Key { get; set; } = string.Empty;

        /// <summary>
        /// Plain title of the tab. Used when <see cref="TitleResource"/>/<see cref="TitleKey"/> are not set or the
        /// key is missing in the resource; the <see cref="Key"/> is the last fallback.
        /// </summary>
        public string? Title { get; set; }

        /// <summary>Resource marker type whose localizer translates <see cref="TitleKey"/>.</summary>
        public Type? TitleResource { get; set; }

        /// <summary>Key of the tab title in <see cref="TitleResource"/>.</summary>
        public string? TitleKey { get; set; }

        /// <summary>Icon of the tab as an SVG string (e.g. a MudBlazor <c>Icons.Material.*</c> value). Optional.</summary>
        public string? Icon { get; set; }

        /// <summary>
        /// Position of the tab as the module wishes it; lower comes first, equal values are ordered by <see cref="Key"/>.
        /// An entry in <see cref="TenantSettingsOptions.ModuleOrder"/> overrides it.
        /// </summary>
        public int Order { get; set; }

        /// <summary>
        /// Comma-separated permissions; the user needs ANY of them to see the tab (same rule as <c>SecureView</c>).
        /// Empty means no restriction.
        /// </summary>
        public string? RequiredPermissions { get; set; }

        /// <summary>
        /// Comma-separated features; ANY of them must be active for the tab to show (same rule as <c>SecureView</c>).
        /// Empty means no restriction.
        /// </summary>
        public string? RequiredFeatures { get; set; }

        /// <summary>
        /// When true, the section is off by default and only shows when the host lists its key in
        /// <see cref="TenantSettingsOptions.EnabledModules"/>. Meant for sections whose content has a home of its
        /// own elsewhere and which some applications prefer to find among the tenant settings as well.
        /// <see cref="TenantSettingsOptions.DisabledModules"/> still wins.
        /// </summary>
        public bool OptIn { get; set; }
    }
}
