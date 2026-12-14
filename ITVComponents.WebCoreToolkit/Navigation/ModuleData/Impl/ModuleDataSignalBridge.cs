using System;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.Logging;
using ITVComponents.WebCoreToolkit.Caching;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ITVComponents.WebCoreToolkit.Navigation.ModuleData.Impl
{
    /// <summary>
    /// Turns the change signal of one context into <see cref="ModuleDataChange"/>s for a set of modules (see
    /// <see cref="ModuleDataExtensions.AddNavigationCounterRefresh{TContext}"/>). Listens for the lifetime of the
    /// host - a hosted service, so the subscription exists before the first circuit asks for it.
    /// </summary>
    /// <typeparam name="TContext">the context whose writes are watched</typeparam>
    internal sealed class ModuleDataSignalBridge<TContext> : IHostedService
    {
        private readonly IServiceProvider services;
        private readonly string topic;
        private readonly string[] moduleUrls;
        private readonly bool escalateUpwards;
        private IEntityChangeSignal<TContext> signal;
        private IModuleDataNotifier notifier;
        private ITenantHierarchy hierarchy;
        private bool tenantScoped;

        public ModuleDataSignalBridge(IServiceProvider services, string topic, string[] moduleUrls, bool escalateUpwards)
        {
            this.services = services;
            this.topic = topic;
            this.moduleUrls = moduleUrls;
            this.escalateUpwards = escalateUpwards;
        }

        /// <inheritdoc />
        public Task StartAsync(CancellationToken cancellationToken)
        {
            signal = services.GetService<IEntityChangeSignal<TContext>>();
            notifier = services.GetService<IModuleDataNotifier>();
            hierarchy = services.GetService<ITenantHierarchy>();
            if (signal == null || notifier == null)
            {
                LogEnvironment.LogEvent($"The menu numbers of {string.Join(", ", moduleUrls)} are not refreshed on writes to topic '{topic}': {(signal == null ? $"no change signal for {typeof(TContext).Name} (entity write tracker active?)" : "no IModuleDataNotifier")}.",
                    LogSeverity.Warning);
                return Task.CompletedTask;
            }

            tenantScoped = signal.SupportsTenantChanges;
            if (tenantScoped)
            {
                signal.TenantChanged += OnTenantChanged;
            }
            else
            {
                LogEnvironment.LogEvent($"The write tracker of {typeof(TContext).Name} does not report tenants - changes of topic '{topic}' refresh the menu numbers in every tenant.",
                    LogSeverity.Report);
                signal.Changed += OnChanged;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken)
        {
            if (signal != null)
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

            return Task.CompletedTask;
        }

        private void OnChanged(string changedTopic)
        {
            if (string.Equals(changedTopic, topic, StringComparison.OrdinalIgnoreCase))
            {
                Publish(null);
            }
        }

        private void OnTenantChanged(TenantChange change)
        {
            if (string.Equals(change.Topic, topic, StringComparison.OrdinalIgnoreCase))
            {
                Publish(ModuleDataExtensions.EscalateUpwards(hierarchy, change.TenantIds, escalateUpwards));
            }
        }

        private void Publish(System.Collections.Generic.IReadOnlyCollection<int> tenantIds)
        {
            foreach (var url in moduleUrls)
            {
                notifier.Publish(new ModuleDataChange(url, tenantIds, origin: ModuleDataOrigins.Signal));
            }
        }
    }
}
