using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ITVComponents.WebCoreToolkit.Blazor.Security
{
    /// <summary>
    /// What a tenant picker builds on: the tenants the user may switch into (flat or as a lazily expanded
    /// tree) and the address of the current page in another tenant. The counterpart of
    /// <see cref="Localization.ICultureSwitcher"/> for the tenant, registered with <c>AddTenantSwitcher()</c>.
    /// <para>
    /// Works with and without a circuit. Without one (static rendering, a full MVC request) the current
    /// address comes from the request, so a host can also build plain links with <see cref="BuildUrlFor"/>
    /// in an MVC view.
    /// </para>
    /// </summary>
    public interface ITenantSwitcher
    {
        /// <summary>
        /// The tenant the current page is showing: from the URL (path segment or query) when it carries one,
        /// otherwise the resolved <c>IPermissionScope</c>. Null when there is none.
        /// </summary>
        string? CurrentTenant { get; }

        /// <summary>
        /// The top-level tenants the user may switch into. On a flat host these are all eligible tenants,
        /// none with children. Never throws: a failed lookup is logged and yields an empty list.
        /// </summary>
        /// <param name="cancellationToken">cancels the lookup</param>
        /// <returns>the root nodes</returns>
        Task<IReadOnlyList<TenantSwitchNode>> GetRootsAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// One level below the given node (lazy tree). Always empty on a flat host, and for a node this
        /// instance did not hand out itself. Never throws: a failed lookup is logged and yields an empty list.
        /// </summary>
        /// <param name="parent">a node returned by this instance</param>
        /// <param name="cancellationToken">cancels the lookup</param>
        /// <returns>the child nodes</returns>
        Task<IReadOnlyList<TenantSwitchNode>> GetChildrenAsync(TenantSwitchNode parent, CancellationToken cancellationToken = default);

        /// <summary>
        /// The address of the current page in another tenant, root-absolute. In path mode the tenant segment
        /// is replaced in place (never prepended), so prefixes in front of it - culture, shared asset, virtual
        /// directory - stay; in query mode the tenant query value is set. Query and fragment are preserved.
        /// </summary>
        /// <param name="tenant">the name of the target tenant</param>
        /// <returns>the address to navigate to</returns>
        string BuildUrlFor(string tenant);

        /// <summary>
        /// The address of another tenant's start page, root-absolute: the base of the current page with the
        /// tenant exchanged (path mode), or the base with only the tenant query value (query mode). For a picker
        /// that should not try to keep the current page, e.g. because it may not exist in the target tenant.
        /// </summary>
        /// <param name="tenant">the name of the target tenant</param>
        /// <returns>the address to navigate to</returns>
        string BuildStartUrlFor(string tenant);

        /// <summary>
        /// Navigates to <see cref="BuildUrlFor"/> with a full page load. Needs a circuit.
        /// </summary>
        /// <param name="tenant">the name of the target tenant</param>
        void SwitchTo(string tenant);
    }
}
