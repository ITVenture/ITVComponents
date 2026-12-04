using System;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.TenantSettings
{
    /// <summary>
    /// Wraps the former standalone page of a settings section. Redirects to <c>/TenantSettings/{Key}</c> when the
    /// page is active, the section is registered and not disabled, and the current user may see it; renders
    /// <see cref="ChildContent"/> (the section on its own) otherwise. The query string is carried over, so return
    /// links of external flows (e.g. a payment provider) still reach the section with their parameters.
    /// </summary>
    /// <example>
    /// <code>
    /// @page "/Account/Manage/Subscription"
    /// &lt;SettingsModuleRedirect Key="billing.subscription"&gt;
    ///     &lt;SubscriptionSettings /&gt;
    /// &lt;/SettingsModuleRedirect&gt;
    /// </code>
    /// </example>
    public sealed class SettingsModuleRedirect : ComponentBase
    {
        private bool redirecting;

        [Inject] private IServiceProvider Services { get; set; } = default!;

        [Inject] private NavigationManager Navigation { get; set; } = default!;

        [Inject] private ILogger<SettingsModuleRedirect> Logger { get; set; } = default!;

        /// <summary>Key of the section this page shows.</summary>
        [Parameter, EditorRequired] public string Key { get; set; } = string.Empty;

        /// <summary>The section rendered when there is no redirect.</summary>
        [Parameter] public RenderFragment? ChildContent { get; set; }

        /// <inheritdoc />
        protected override void OnInitialized()
        {
            var registry = Services.GetService<ISettingsModuleRegistry>();
            if (registry is not { IsActive: true })
            {
                return;
            }

            var module = registry.Find(Key);
            if (module == null)
            {
                if (registry.IsRegistered(Key))
                {
                    Logger.LogDebug("Settings module '{Key}' is disabled for the tenant settings page; its own route is shown.", Key);
                }
                else
                {
                    Logger.LogWarning("Redirect to the tenant settings page names the key '{Key}', which no settings module is registered under; the page is shown on its own route.", Key);
                }

                return;
            }

            if (!Services.GetRequiredService<ISettingsModuleAccess>().CanSee(module))
            {
                Logger.LogDebug("The current user may not see settings module '{Key}' on the tenant settings page; its own route is shown.", Key);
                return;
            }

            redirecting = true;
            var query = Navigation.ToAbsoluteUri(Navigation.Uri).Query;
            Navigation.NavigateTo(SettingsModuleExtensions.SectionLink(module.Key) + query, replace: true);
        }

        /// <inheritdoc />
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (!redirecting)
            {
                builder.AddContent(0, ChildContent);
            }
        }
    }
}
