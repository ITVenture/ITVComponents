using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData;
using ITVComponents.WebCoreToolkit.Net.TelerikUi.AdminViews.Hubs;
using ITVComponents.WebCoreToolkit.Net.TelerikUi.AdminViews.ViewModel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ITVComponents.WebCoreToolkit.Net.TelerikUi.AdminViews.Extensions
{
    public static class ServicesExtensions
    {
        public static async Task NotifyFrontendAsync(this IServiceProvider services, NotificationModel notification)
        {
            await GlobalNotificationHub.NotifyAsync(services, notification);
        }

        public static async Task NotifyDataChangeAsync(this IServiceProvider services, string entryPoint, string tenantName, string roleName, string targetGrid)
        {
            await NotifyFrontendAsync(services, new NotificationModel
            {
                Topic = "ModuleData",
                TenantName = tenantName,
                RoleName = roleName,
                Url = entryPoint,
                Data = new Dictionary<string, object>
                {
                    { "listName", targetGrid }
                }
            });
            PublishToBlazor(services, entryPoint, tenantName, null, roleName, targetGrid);
        }

        public static async Task NotifyDataChangeAsync(this IServiceProvider services, string entryPoint, string tenantName, string targetGrid, string[] requiredPermissions)
        {
            await NotifyFrontendAsync(services, new NotificationModel
            {
                Topic = "ModuleData",
                TenantName = tenantName,
                UsersWithPermissions=requiredPermissions,
                Url = entryPoint,
                Data = new Dictionary<string, object>
                {
                    { "listName", targetGrid }
                }
            });
            PublishToBlazor(services, entryPoint, tenantName, requiredPermissions, null, targetGrid);
        }

        /// <summary>
        /// Hands an MVC data-change notification to the Blazor side as well (menu numbers, <c>ModuleDataWatcher</c>),
        /// so one call at the writing place serves both UIs. Marked with its origin, so the bridge back to the hub
        /// does not send it a second time. Skipped silently where no Blazor broker is registered - a pure MVC host.
        /// </summary>
        private static void PublishToBlazor(IServiceProvider services, string entryPoint, string tenantName, string[] requiredPermissions, string roleName, string targetGrid)
        {
            if (services.GetService<IModuleDataNotifier>() != null)
            {
                services.NotifyModuleDataChanged(entryPoint, tenantName, requiredPermissions, targetGrid,
                    roleName: roleName, origin: ModuleDataOrigins.Mvc);
            }
        }
    }
}
