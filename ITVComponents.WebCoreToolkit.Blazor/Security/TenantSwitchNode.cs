namespace ITVComponents.WebCoreToolkit.Blazor.Security
{
    /// <summary>
    /// A tenant as a picker shows it. Deliberately without the role ids a tree level needs to expand: those
    /// stay with the <see cref="ITenantSwitcher"/> that handed the node out, on the server.
    /// </summary>
    public sealed class TenantSwitchNode
    {
        internal TenantSwitchNode(string tenantName, string displayName, bool hasChildren, bool isCurrent)
        {
            TenantName = tenantName;
            DisplayName = string.IsNullOrEmpty(displayName) ? tenantName : displayName;
            HasChildren = hasChildren;
            IsCurrent = isCurrent;
        }

        /// <summary>The tenant's name, as it goes into the URL.</summary>
        public string TenantName { get; }

        /// <summary>The name to show; the tenant name when the tenant has no display name.</summary>
        public string DisplayName { get; }

        /// <summary>Whether the node can be expanded. Always false on a flat host.</summary>
        public bool HasChildren { get; }

        /// <summary>Whether this is the tenant the current page is showing.</summary>
        public bool IsCurrent { get; }
    }
}
