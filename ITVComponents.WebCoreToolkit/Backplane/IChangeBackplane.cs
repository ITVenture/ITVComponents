using System;

namespace ITVComponents.WebCoreToolkit.Backplane
{
    /// <summary>
    /// The transport that carries change notifications between the instances of an application (several nodes
    /// behind a load balancer). The toolkit only hands it text on a named channel and takes text back - the host
    /// supplies the actual transport (Redis pub/sub, Service Bus, Postgres NOTIFY, ...) as a singleton.
    /// </summary>
    /// <remarks>
    /// <para>What travels across it: the entity writes of a context (<c>UseEntityWriteBackplane&lt;TContext&gt;</c>)
    /// - so buffers, the menu, permission caches and change-driven re-renders invalidate on every node - and the
    /// module data changes (<c>AddModuleDataBackplane</c>).</para>
    /// <para>An implementation may deliver a node's own messages back to it: the toolkit recognizes and drops
    /// them. It must not block <see cref="Publish"/> on the network for long - it is called right after a save.
    /// Delivery is best effort: a lost message means a stale value until the next change, not a broken state.</para>
    /// </remarks>
    public interface IChangeBackplane
    {
        /// <summary>
        /// Sends a message to every node (the own one included or not, either is fine).
        /// </summary>
        /// <param name="channel">the channel, e.g. <c>itv:writes:MyContext</c></param>
        /// <param name="message">the message text</param>
        void Publish(string channel, string message);

        /// <summary>
        /// Raised for every message that arrives: (channel, message). Must be raised for every channel the toolkit
        /// published on - an implementation that subscribes per channel subscribes on the first
        /// <see cref="Subscribe"/> for it.
        /// </summary>
        event Action<string, string> Received;

        /// <summary>
        /// Announces that messages of a channel are wanted. Called once per channel at start.
        /// </summary>
        /// <param name="channel">the channel</param>
        void Subscribe(string channel);
    }
}
