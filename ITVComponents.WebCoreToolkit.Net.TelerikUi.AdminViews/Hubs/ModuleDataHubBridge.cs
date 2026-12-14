using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData;
using ITVComponents.WebCoreToolkit.Net.TelerikUi.AdminViews.ViewModel;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Net.TelerikUi.AdminViews.Hubs
{
    /// <summary>
    /// Forwards <see cref="ModuleDataChange"/>s published on the Blazor side (<c>NotifyModuleDataChanged</c>, declared
    /// counter refreshes) to the MVC <see cref="GlobalNotificationHub"/> as topic <c>ModuleData</c> - the message
    /// Notifications.js turns into a counter refresh or a list reload. Changes that came from the MVC path are
    /// skipped: the hub already sent them.
    /// </summary>
    internal sealed class ModuleDataHubBridge : IHostedService
    {
        private readonly IModuleDataNotifier notifier;
        private readonly IServiceScopeFactory scopeFactory;
        private readonly ITenantHierarchy hierarchy;
        private readonly ILogger<ModuleDataHubBridge> logger;
        private readonly bool hubHasBackplane;

        public ModuleDataHubBridge(IModuleDataNotifier notifier, IServiceScopeFactory scopeFactory, ILogger<ModuleDataHubBridge> logger, IServiceProvider services, bool hubHasBackplane)
        {
            this.hubHasBackplane = hubHasBackplane;
            this.notifier = notifier;
            this.scopeFactory = scopeFactory;
            this.logger = logger;
            hierarchy = services.GetService<ITenantHierarchy>();
        }

        /// <inheritdoc />
        public Task StartAsync(CancellationToken cancellationToken)
        {
            notifier.Changed += OnChanged;
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken)
        {
            notifier.Changed -= OnChanged;
            return Task.CompletedTask;
        }

        private void OnChanged(ModuleDataChange change)
        {
            if (!ShouldForward(change, hubHasBackplane))
            {
                return;
            }

            _ = ForwardAsync(change);
        }

        /// <summary>
        /// Whether this instance has to send the change to its hub.
        /// <list type="bullet">
        /// <item>Arose here through MVC: the hub already sent it.</item>
        /// <item>Arose here otherwise: yes.</item>
        /// <item>Arrived from another instance: only when the hub is not scaled out itself - then this instance's
        /// browsers can only be reached from here; with a SignalR backplane the originating instance reached them.</item>
        /// </list>
        /// </summary>
        internal static bool ShouldForward(ModuleDataChange change, bool hubHasBackplane)
            => change.IsRemote
                ? !hubHasBackplane
                : !string.Equals(change.Origin, ModuleDataOrigins.Mvc, StringComparison.Ordinal);

        private async Task ForwardAsync(ModuleDataChange change)
        {
            try
            {
                // The hub resolves the roles behind the permissions through the (scoped) security repository.
                using var scope = scopeFactory.CreateScope();
                foreach (var notification in ToNotifications(change))
                {
                    await GlobalNotificationHub.NotifyAsync(scope.ServiceProvider, notification);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not forward the module data change of {ModuleUrl} to the MVC notification hub.", change.ModuleUrl);
            }
        }

        private IEnumerable<NotificationModel> ToNotifications(ModuleDataChange change)
        {
            var data = new Dictionary<string, object> { { "listName", change.ListName } };
            if (change.IsGlobal)
            {
                yield return new NotificationModel
                {
                    Topic = "ModuleData",
                    Url = change.ModuleUrl,
                    Broadcast = true,
                    Data = data
                };
                yield break;
            }

            foreach (var tenantId in change.TenantIds)
            {
                var tenantName = hierarchy?.NameOf(tenantId);
                if (string.IsNullOrEmpty(tenantName))
                {
                    logger.LogWarning("Module data change of {ModuleUrl}: tenant {TenantId} has no known name and is not notified through the MVC hub.", change.ModuleUrl, tenantId);
                    continue;
                }

                yield return new NotificationModel
                {
                    Topic = "ModuleData",
                    Url = change.ModuleUrl,
                    TenantName = tenantName,
                    RoleName = change.RoleName,
                    UsersWithPermissions = change.RequiredPermissions,
                    Data = data
                };
            }
        }
    }
}
