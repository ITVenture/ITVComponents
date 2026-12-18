namespace ITVComponents.WebCoreToolkit.EntityFramework.ReportQueries.Abstractions
{
    /// <summary>
    /// What the catalog needs to know about the caller: the current tenant and its ancestors, and whether the user has a
    /// permission and the tenant a feature. The default implementation reads the abstractions of the toolkit; tests and
    /// hosts without the toolkit security can provide their own
    /// </summary>
    public interface IReportQueryAccess
    {
        /// <summary>Gets the id of the current tenant, or null when there is none (then no query is available)</summary>
        int? CurrentTenantId { get; }

        /// <summary>Gets the ancestors of a tenant, nearest first, without the tenant itself; empty for a flat model</summary>
        IReadOnlyList<int> AncestorsOf(int tenantId);

        /// <summary>Gets whether the current user has the permission in the current tenant</summary>
        bool HasPermission(string permission);

        /// <summary>Gets whether the current tenant has the feature</summary>
        bool HasFeature(string feature);
    }
}
