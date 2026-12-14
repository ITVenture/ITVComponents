using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.WebCoreToolkit.Routing;
using ITVComponents.WebCoreToolkit.Security;

namespace ITVComponents.WebCoreToolkit.Navigation.ModuleData
{
    /// <summary>
    /// "The data behind this module changed": recount its menu number, reload its list. The Blazor counterpart of
    /// the MVC notification topic <c>ModuleData</c> (Notifications.js), which it is bridged to.
    /// </summary>
    public sealed class ModuleDataChange
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ModuleDataChange"/> class.
        /// </summary>
        /// <param name="moduleUrl">the module url as stored in the menu (normalized here)</param>
        /// <param name="tenantIds">the tenants concerned, or null for every tenant</param>
        /// <param name="requiredPermissions">the permissions a receiver needs, or null</param>
        /// <param name="roleName">the role a receiver needs (MVC), or null</param>
        /// <param name="listName">the list on the module page to reload, or null</param>
        /// <param name="origin">where the notification came from - lets a bridge skip what it published itself</param>
        public ModuleDataChange(string moduleUrl, IReadOnlyCollection<int> tenantIds, string[] requiredPermissions = null,
            string roleName = null, string listName = null, string origin = null)
        {
            ModuleUrl = AppLinkPath.Normalize(moduleUrl);
            TenantIds = tenantIds;
            RequiredPermissions = requiredPermissions;
            RoleName = roleName;
            ListName = listName;
            Origin = origin;
        }

        /// <summary>The changed module, in the form <see cref="Models.NavigationMenu.ModuleUrl"/> has.</summary>
        public string ModuleUrl { get; }

        /// <summary>The tenants concerned (with their ancestors when escalated upwards), or null for all.</summary>
        public IReadOnlyCollection<int> TenantIds { get; }

        /// <summary>True when every tenant is concerned.</summary>
        public bool IsGlobal => TenantIds == null;

        /// <summary>The permissions a receiver needs to be concerned, or null.</summary>
        public string[] RequiredPermissions { get; }

        /// <summary>The role a receiver needs (MVC hub routing), or null.</summary>
        public string RoleName { get; }

        /// <summary>The list on the module page that should reload itself, or null.</summary>
        public string ListName { get; }

        /// <summary>The publisher (e.g. <see cref="ModuleDataOrigins.Mvc"/>), or null.</summary>
        public string Origin { get; }

        /// <summary>
        /// True when the change was published on another instance and arrived over the
        /// <see cref="Backplane.IChangeBackplane"/>. The MVC hub bridge uses it to decide whether its own browsers
        /// still need the message.
        /// </summary>
        public bool IsRemote { get; private init; }

        /// <summary>The transport form of a change.</summary>
        internal sealed class Transport
        {
            public string ModuleUrl { get; set; }

            public int[] TenantIds { get; set; }

            public string[] RequiredPermissions { get; set; }

            public string RoleName { get; set; }

            public string ListName { get; set; }

            public string Origin { get; set; }
        }

        internal Transport ToTransport() => new()
        {
            ModuleUrl = ModuleUrl, TenantIds = TenantIds?.ToArray(), RequiredPermissions = RequiredPermissions,
            RoleName = RoleName, ListName = ListName, Origin = Origin
        };

        internal static ModuleDataChange FromRemote(Transport t)
            => new(t.ModuleUrl, t.TenantIds, t.RequiredPermissions, t.RoleName, t.ListName, t.Origin) { IsRemote = true };

        /// <summary>
        /// Whether the change concerns a receiver in the given tenant. Data of a module is not inherited by child
        /// tenants, so only the listed tenants are concerned - a parent only when the publisher escalated upwards.
        /// An unidentifiable tenant counts as concerned: one recount too many beats a stale number.
        /// </summary>
        /// <param name="tenantName">the receiver's tenant</param>
        /// <param name="hierarchy">the tenant tree, or null</param>
        /// <returns>true when the receiver has to react</returns>
        public bool Concerns(string tenantName, ITenantHierarchy hierarchy)
        {
            if (IsGlobal || hierarchy == null || string.IsNullOrEmpty(tenantName))
            {
                return true;
            }

            var id = hierarchy.IdOf(tenantName);
            return id == null || TenantIds.Contains(id.Value);
        }

        /// <summary>
        /// Whether the change is about the given module url (compared in normalized form, case-insensitive).
        /// </summary>
        /// <param name="moduleUrl">the module url to compare with</param>
        /// <returns>true for the same module</returns>
        public bool IsAbout(string moduleUrl)
            => string.Equals(ModuleUrl?.TrimEnd('/'), AppLinkPath.Normalize(moduleUrl)?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Well-known values of <see cref="ModuleDataChange.Origin"/>.</summary>
    public static class ModuleDataOrigins
    {
        /// <summary>Published by the MVC notification path (<c>NotifyDataChangeAsync</c>).</summary>
        public const string Mvc = "mvc";

        /// <summary>Published from an entity change signal (declarative counter refresh).</summary>
        public const string Signal = "signal";
    }
}
