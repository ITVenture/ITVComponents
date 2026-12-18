using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ITVComponents.WebCoreToolkit.Configuration
{
    /// <summary>
    /// Reads the raw rows of a tenant setting at named tenants, without inheritance and without the tenant filter of the
    /// caller. For services that must know WHERE a setting is stored (own or inherited) or must read the settings of a
    /// tenant other than the current one, e.g. the owner of an entity.
    /// </summary>
    /// <remarks>
    /// Registered by <c>UseTenantSettings&lt;TContext&gt;</c> of TenantSecurity. It does not check any permission: the
    /// caller decides which tenants it may look at. Writing goes through <see cref="IScopedSettingsProvider"/>.
    /// </remarks>
    public interface ITenantSettingRows
    {
        /// <summary>The rows of the setting <paramref name="key"/> at the given tenants, in no particular order.</summary>
        /// <param name="key">the settings key</param>
        /// <param name="tenantIds">the tenants to read</param>
        /// <param name="jsonSetting">read the JSON (true) or the literal (false) setting</param>
        /// <param name="cancellationToken">cancels the read</param>
        Task<IReadOnlyList<TenantSettingRow>> ReadAsync(string key, IReadOnlyCollection<int> tenantIds, bool jsonSetting, CancellationToken cancellationToken = default);
    }

    /// <summary>A stored tenant setting.</summary>
    /// <param name="TenantId">the tenant that holds it</param>
    /// <param name="Value">its value</param>
    /// <param name="Inheritable">whether sub tenants see it (always true in a flat tenant model)</param>
    public sealed record TenantSettingRow(int TenantId, string Value, bool Inheritable);
}
