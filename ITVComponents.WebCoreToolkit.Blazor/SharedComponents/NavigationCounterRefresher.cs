using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Navigation;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Keeps the numbers of an already drawn navigation menu current: wrap the host's menu with it. When the data
    /// behind a module changes (<see cref="ModuleDataExtensions.NotifyModuleDataChanged"/>, or a declared
    /// <see cref="ModuleDataExtensions.AddNavigationCounterRefresh{TContext}"/>) and the change concerns this
    /// circuit's tenant, the module's counter query runs again and the menu redraws - only when a number changed.
    /// </summary>
    /// <example>
    /// <code>
    /// &lt;NavigationCounterRefresher&gt;
    ///     @foreach (var item in Navigator.SiteNavigation) { &lt;NavMenuItem Item="item" /&gt; }
    /// &lt;/NavigationCounterRefresher&gt;
    /// </code>
    /// </example>
    public class NavigationCounterRefresher : ModuleDataReceiverBase
    {
        private INavigator? navigator;

        /// <summary>Invoked after numbers changed, before the re-render.</summary>
        [Parameter] public EventCallback OnChanged { get; set; }

        /// <inheritdoc />
        protected override void OnInitialized()
        {
            navigator = CircuitServices.GetService<INavigator>();
            base.OnInitialized();
        }

        /// <inheritdoc />
        protected override bool IsOfInterest(ModuleDataChange change)
            => navigator != null;

        /// <inheritdoc />
        protected override async Task HandleAsync(IReadOnlyList<ModuleDataChange> changes)
        {
            bool changed = false;
            foreach (var url in changes.Select(c => c.ModuleUrl).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (navigator!.HasCounter(url))
                {
                    changed |= navigator.RefreshCounters(url);
                }
            }

            if (changed)
            {
                Logger?.LogDebug("Menu numbers refreshed for {Modules}.", string.Join(", ", changes.Select(c => c.ModuleUrl).Distinct()));
                await OnChanged.InvokeAsync();
            }
        }
    }
}
