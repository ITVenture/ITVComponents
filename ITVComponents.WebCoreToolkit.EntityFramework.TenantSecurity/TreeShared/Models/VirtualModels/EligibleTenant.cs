namespace ITVComponents.WebCoreToolkit.EntityFramework.TenantSecurity.TreeShared.Models.VirtualModels
{
    /// <summary>
    /// A tenant a user may switch to, as delivered by
    /// <see cref="Helpers.GlobalDbObjectNaming.EligibleTenantsMethod"/>. Not part of the model: it is read with
    /// <c>Database.SqlQueryRaw</c>, so adding it changes neither the model snapshot nor any migration.
    /// </summary>
    public class EligibleTenant
    {
        /// <summary>
        /// The id of the tenant.
        /// </summary>
        public int TenantId { get; set; }

        /// <summary>
        /// The name of the tenant.
        /// </summary>
        public string TenantName { get; set; }

        /// <summary>
        /// The display name of the tenant.
        /// </summary>
        public string DisplayName { get; set; }

        /// <summary>
        /// True when the user is a member of this tenant itself and holds a role there; false when the tenant is only
        /// reached through a role of a tenant above it.
        /// </summary>
        public bool DirectlyAssigned { get; set; }
    }
}
