using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.WebCoreToolkit.Security;

namespace ITVComponents.WebCoreToolkit.Caching
{
    /// <summary>
    /// A change of a topic together with the tenants it concerns - the tenant-scoped counterpart of the plain
    /// topic that <see cref="IEntityChangeSignal.Changed"/> reports.
    /// </summary>
    /// <remarks>
    /// <see cref="TenantIds"/> null means GLOBAL: global entities, or rows whose tenant could not be determined.
    /// Such a change concerns everybody - it is never narrowed down by guessing.
    /// </remarks>
    public sealed class TenantChange
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TenantChange"/> class.
        /// </summary>
        /// <param name="topic">the changed topic</param>
        /// <param name="tenantIds">the concerned tenants, or null for global</param>
        /// <param name="inheritsDownwards">whether the topic's data is inherited by child tenants</param>
        public TenantChange(string topic, IReadOnlyCollection<int> tenantIds, bool inheritsDownwards)
        {
            Topic = topic;
            TenantIds = tenantIds;
            InheritsDownwards = inheritsDownwards;
        }

        /// <summary>The changed topic.</summary>
        public string Topic { get; }

        /// <summary>The tenants whose rows were written, or null when the change is global.</summary>
        public IReadOnlyCollection<int> TenantIds { get; }

        /// <summary>True when the change concerns every tenant.</summary>
        public bool IsGlobal => TenantIds == null;

        /// <summary>
        /// True when child tenants inherit the topic's data (roles, permissions, settings in a tenant hierarchy):
        /// a change in a tenant then also concerns its descendants. Set per topic via
        /// <see cref="EntitySignalOptions.InheritsDownwards"/>.
        /// </summary>
        public bool InheritsDownwards { get; }

        /// <summary>
        /// Whether this change concerns a receiver in the given tenant: always for a global change, when the
        /// tenant is among <see cref="TenantIds"/>, and - for a topic that <see cref="InheritsDownwards"/> - when
        /// one of the tenant's ancestors is. When the tenant cannot be identified the answer is yes: a receiver
        /// must rather refresh once too often than show stale data.
        /// </summary>
        /// <param name="tenantName">the receiver's tenant (e.g. <see cref="IPermissionScope.PermissionPrefix"/>)</param>
        /// <param name="hierarchy">the tenant tree, or null when none is registered</param>
        /// <returns>true when the receiver has to react</returns>
        public bool Concerns(string tenantName, ITenantHierarchy hierarchy)
        {
            if (IsGlobal || hierarchy == null || string.IsNullOrEmpty(tenantName))
            {
                return true;
            }

            var tenantId = hierarchy.IdOf(tenantName);
            if (tenantId == null)
            {
                return true;
            }

            if (TenantIds.Contains(tenantId.Value))
            {
                return true;
            }

            return InheritsDownwards && hierarchy.AncestorsOf(tenantId.Value).Any(TenantIds.Contains);
        }
    }
}
