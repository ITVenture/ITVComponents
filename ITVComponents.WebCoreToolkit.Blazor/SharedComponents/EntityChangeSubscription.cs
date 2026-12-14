using System;
using ITVComponents.WebCoreToolkit.Caching;
using ITVComponents.WebCoreToolkit.Security;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Subscribes a component to one topic of an <see cref="IEntityChangeSignal"/> - on the tenant-scoped channel
    /// when the signal offers it and the component wants it, otherwise on the global one.
    /// </summary>
    /// <remarks>
    /// The signal fires on a thread-pool thread. Whether a tenant-scoped change concerns the component reads the
    /// circuit's <see cref="IPermissionScope"/>, which must not happen there - so the decision is handed to the
    /// component as a function it evaluates on its own synchronization context.
    /// </remarks>
    internal sealed class EntityChangeSubscription : IDisposable
    {
        private readonly IEntityChangeSignal signal;
        private readonly Func<string> watch;
        private readonly IPermissionScope? permissionScope;
        private readonly ITenantHierarchy? hierarchy;
        private readonly Action<Func<bool>> onChange;
        private readonly bool tenantScoped;

        /// <summary>
        /// Initializes a new instance and subscribes.
        /// </summary>
        /// <param name="signal">the signal to watch</param>
        /// <param name="tenantScoped">true to react only to changes that concern the circuit's tenant</param>
        /// <param name="watch">the watched topic (read on every change, so a changed parameter applies)</param>
        /// <param name="permissionScope">the circuit's scope, which names its tenant</param>
        /// <param name="hierarchy">the tenant tree</param>
        /// <param name="onChange">invoked on the signal's thread with the "does it concern me" decision, to be
        /// evaluated on the component's synchronization context</param>
        public EntityChangeSubscription(IEntityChangeSignal signal, bool tenantScoped, Func<string> watch,
            IPermissionScope? permissionScope, ITenantHierarchy? hierarchy, Action<Func<bool>> onChange)
        {
            this.signal = signal;
            this.watch = watch;
            this.permissionScope = permissionScope;
            this.hierarchy = hierarchy;
            this.onChange = onChange;
            this.tenantScoped = tenantScoped && signal.SupportsTenantChanges;
            if (this.tenantScoped)
            {
                signal.TenantChanged += OnTenantChanged;
            }
            else
            {
                signal.Changed += OnChanged;
            }
        }

        /// <summary>True when the subscription runs on the tenant-scoped channel.</summary>
        public bool IsTenantScoped => tenantScoped;

        private void OnChanged(string topic)
        {
            if (string.Equals(topic, watch(), StringComparison.OrdinalIgnoreCase))
            {
                onChange(() => true);
            }
        }

        private void OnTenantChanged(TenantChange change)
        {
            if (!string.Equals(change.Topic, watch(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (change.IsGlobal)
            {
                onChange(() => true);
                return;
            }

            onChange(() => change.Concerns(permissionScope?.PermissionPrefix, hierarchy));
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (tenantScoped)
            {
                signal.TenantChanged -= OnTenantChanged;
            }
            else
            {
                signal.Changed -= OnChanged;
            }
        }
    }
}
