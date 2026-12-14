using System;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Backplane;

namespace ITVComponents.WebCoreToolkit.Navigation.ModuleData.Impl
{
    /// <summary>
    /// <see cref="IModuleDataNotifier"/> across instances: a change published here is delivered locally and sent over
    /// the <see cref="IChangeBackplane"/>; a change of another instance is delivered locally, marked
    /// <see cref="ModuleDataChange.IsRemote"/>, and not sent on - so nothing circulates.
    /// </summary>
    internal sealed class BackplaneModuleDataNotifier : IModuleDataNotifier
    {
        internal const string Channel = "itv:moduledata";

        private readonly ModuleDataNotifier local = new();
        private readonly IChangeBackplane backplane;
        private readonly BackplaneNode node;

        public BackplaneModuleDataNotifier(IChangeBackplane backplane, BackplaneNode node)
        {
            this.backplane = backplane;
            this.node = node;
            backplane.Received += OnReceived;
            backplane.Subscribe(Channel);
        }

        /// <inheritdoc />
        public event Action<ModuleDataChange> Changed
        {
            add => local.Changed += value;
            remove => local.Changed -= value;
        }

        /// <inheritdoc />
        public void Publish(ModuleDataChange change)
        {
            if (change == null)
            {
                return;
            }

            local.Publish(change);
            if (change.IsRemote)
            {
                // re-published by a receiver: it came from another instance, which already sent it to everyone
                return;
            }

            try
            {
                backplane.Publish(Channel, BackplaneEnvelope.Wrap(node, change.ToTransport()));
            }
            catch (Exception ex)
            {
                LogEnvironment.LogEvent($"The module data change of '{change.ModuleUrl}' could not be sent to the other instances: {ex.OutlineException()}",
                    LogSeverity.Error);
            }
        }

        private void OnReceived(string channel, string message)
        {
            if (channel != Channel
                || !BackplaneEnvelope.TryUnwrap<ModuleDataChange.Transport>(node, channel, message, out var transport)
                || transport == null)
            {
                return;
            }

            local.Publish(ModuleDataChange.FromRemote(transport));
        }
    }
}
