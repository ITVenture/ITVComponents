using System;

namespace ITVComponents.WebCoreToolkit.Navigation.ModuleData
{
    /// <summary>
    /// Process-wide broker for <see cref="ModuleDataChange"/>s: publishers say which module's data changed and for
    /// which tenants, receivers (the menu counter of every circuit, a page's list, the MVC notification hub) decide
    /// whether it concerns them.
    /// </summary>
    /// <remarks>
    /// Only within one process - like the entity change signal. Several instances behind a load balancer would
    /// need a backplane that forwards <see cref="Publish"/> to the others.
    /// </remarks>
    public interface IModuleDataNotifier
    {
        /// <summary>
        /// Raised for every published change, on a thread-pool thread. Handlers must marshal to their own
        /// synchronization context and must not block.
        /// </summary>
        event Action<ModuleDataChange> Changed;

        /// <summary>
        /// Publishes a change. Returns immediately; the receivers are notified off the caller's thread.
        /// </summary>
        /// <param name="change">the change</param>
        void Publish(ModuleDataChange change);
    }
}
