using System;
using System.Threading;
using ITVComponents.Helpers;
using ITVComponents.Logging;

namespace ITVComponents.WebCoreToolkit.Navigation.ModuleData.Impl
{
    /// <summary>
    /// In-process <see cref="IModuleDataNotifier"/>: hands every change to each subscriber on the thread pool, one
    /// by one, so neither a slow nor a failing receiver delays the publisher or the other receivers.
    /// </summary>
    internal sealed class ModuleDataNotifier : IModuleDataNotifier
    {
        /// <inheritdoc />
        public event Action<ModuleDataChange> Changed;

        /// <inheritdoc />
        public void Publish(ModuleDataChange change)
        {
            if (change == null || Changed == null)
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(_ => Dispatch(change));
        }

        private void Dispatch(ModuleDataChange change)
        {
            var handler = Changed;
            if (handler == null)
            {
                return;
            }

            foreach (var subscriber in handler.GetInvocationList())
            {
                try
                {
                    ((Action<ModuleDataChange>)subscriber)(change);
                }
                catch (Exception ex)
                {
                    LogEnvironment.LogEvent($"A receiver of the module data change for '{change.ModuleUrl}' failed: {ex.OutlineException()}",
                        LogSeverity.Error);
                }
            }
        }
    }
}
