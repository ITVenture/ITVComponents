using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData;
using Microsoft.AspNetCore.Components;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Lets a page react when the data behind its module changes - the Blazor counterpart of the MVC
    /// <c>ListUpdate4&lt;listName&gt;</c> event: e.g. a list of new bookings reloads itself when a booking comes in.
    /// Reacts only to changes of <see cref="Url"/> that concern the circuit's tenant and whose permissions
    /// (<see cref="ModuleDataChange.RequiredPermissions"/>) the user holds.
    /// </summary>
    /// <example>
    /// <code>&lt;ModuleDataWatcher Url="/Calendar/Bookings" OnChanged="ReloadAsync" /&gt;</code>
    /// </example>
    public class ModuleDataWatcher : ModuleDataReceiverBase
    {
        /// <summary>The module url to watch, as stored in the menu.</summary>
        [Parameter, EditorRequired] public string Url { get; set; } = string.Empty;

        /// <summary>
        /// Optional: only react to changes addressed to this list - or to changes that name no list at all.
        /// </summary>
        [Parameter] public string? ListName { get; set; }

        /// <summary>Invoked once per collected batch of relevant changes, on the renderer's context.</summary>
        [Parameter] public EventCallback<IReadOnlyList<ModuleDataChange>> OnChanged { get; set; }

        /// <inheritdoc />
        protected override bool IsOfInterest(ModuleDataChange change)
            => change.IsAbout(Url)
               && (string.IsNullOrEmpty(ListName) || string.IsNullOrEmpty(change.ListName)
                   || string.Equals(ListName, change.ListName, StringComparison.OrdinalIgnoreCase));

        /// <inheritdoc />
        protected override async Task HandleAsync(IReadOnlyList<ModuleDataChange> changes)
        {
            var permitted = changes
                .Where(c => c.RequiredPermissions == null || c.RequiredPermissions.Length == 0
                            || CircuitServices.VerifyUserPermissions(c.RequiredPermissions))
                .ToArray();
            if (permitted.Length != 0)
            {
                await OnChanged.InvokeAsync(permitted);
            }
        }
    }
}
