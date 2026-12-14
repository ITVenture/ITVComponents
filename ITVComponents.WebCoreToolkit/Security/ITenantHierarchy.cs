using System.Collections.Generic;

namespace ITVComponents.WebCoreToolkit.Security
{
    /// <summary>
    /// Process-wide, buffered view of the tenants: name to id, and the ancestors of a tenant. Answers from memory,
    /// so a change notification can be routed along the tenant tree without a query per receiver.
    /// </summary>
    /// <remarks>
    /// In a flat tenant model every tenant is a root and <see cref="AncestorsOf"/> is empty.
    /// </remarks>
    public interface ITenantHierarchy
    {
        /// <summary>
        /// The id of the tenant with the given name (case-insensitive), or null when there is none.
        /// </summary>
        /// <param name="tenantName">the tenant's name</param>
        /// <returns>its id, or null</returns>
        int? IdOf(string tenantName);

        /// <summary>
        /// The name of the tenant with the given id, or null when there is none.
        /// </summary>
        /// <param name="tenantId">the tenant's id</param>
        /// <returns>its name, or null</returns>
        string NameOf(int tenantId);

        /// <summary>
        /// The ancestors of a tenant, nearest first, without the tenant itself. Empty for a root tenant, a flat
        /// tenant model or an unknown id.
        /// </summary>
        /// <param name="tenantId">the tenant's id</param>
        /// <returns>its ancestors</returns>
        IReadOnlyList<int> AncestorsOf(int tenantId);
    }
}
