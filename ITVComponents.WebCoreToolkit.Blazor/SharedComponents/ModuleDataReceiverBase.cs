using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ITVComponents.WebCoreToolkit.Blazor.SharedComponents
{
    /// <summary>
    /// Receives <see cref="ModuleDataChange"/>s for a circuit: collects them for <see cref="DebounceMilliseconds"/>,
    /// then hands the ones that concern the circuit's tenant to <see cref="HandleAsync"/> - once, on the circuit's
    /// synchronization context. Many writes in a short time thus cost one reaction per circuit, not one per write.
    /// </summary>
    public abstract class ModuleDataReceiverBase : ComponentBase, IDisposable
    {
        private readonly List<ModuleDataChange> pending = new();
        private IModuleDataNotifier? notifier;
        private IPermissionScope? permissionScope;
        private ITenantHierarchy? hierarchy;
        private bool collecting;
        private bool disposed;

        [Inject] private IServiceProvider Services { get; set; } = default!;

        /// <summary>
        /// How long changes are collected before the circuit reacts, in milliseconds. 0 reacts to every change on
        /// its own.
        /// </summary>
        [Parameter] public int DebounceMilliseconds { get; set; } = 500;

        /// <summary>The content to render (re-rendered after a reaction).</summary>
        [Parameter] public RenderFragment? ChildContent { get; set; }

        /// <summary>The services of the circuit.</summary>
        protected IServiceProvider CircuitServices => Services;

        /// <summary>The logger of the derived component.</summary>
        protected ILogger? Logger { get; private set; }

        /// <inheritdoc />
        protected override void OnInitialized()
        {
            notifier = Services.GetService<IModuleDataNotifier>();
            permissionScope = Services.GetService<IPermissionScope>();
            hierarchy = Services.GetService<ITenantHierarchy>();
            Logger = (ILogger?)Services.GetService(typeof(ILogger<>).MakeGenericType(GetType()));
            if (notifier != null)
            {
                notifier.Changed += OnModuleDataChanged;
            }
            else
            {
                Logger?.LogWarning("{Component} receives no module data changes: no IModuleDataNotifier is registered (UseNavigator / AddModuleDataNotifications).", GetType().Name);
            }
        }

        /// <summary>
        /// Whether a change is of interest at all - evaluated on the notifier's thread, so it must not touch
        /// circuit state that is not thread-safe. Filters cheaply before anything is marshalled.
        /// </summary>
        /// <param name="change">the change</param>
        /// <returns>true to collect it</returns>
        protected abstract bool IsOfInterest(ModuleDataChange change);

        /// <summary>
        /// Reacts to the collected changes that concern the circuit's tenant. Runs on the circuit's
        /// synchronization context; the component re-renders afterwards.
        /// </summary>
        /// <param name="changes">the changes, never empty</param>
        protected abstract Task HandleAsync(IReadOnlyList<ModuleDataChange> changes);

        private void OnModuleDataChanged(ModuleDataChange change)
        {
            if (disposed || !IsOfInterest(change))
            {
                return;
            }

            lock (pending)
            {
                pending.Add(change);
                if (collecting)
                {
                    return;
                }

                collecting = true;
            }

            _ = Task.Delay(Math.Max(0, DebounceMilliseconds)).ContinueWith(_ => InvokeAsync(ProcessAsync), TaskScheduler.Default);
        }

        private async Task ProcessAsync()
        {
            ModuleDataChange[] collected;
            lock (pending)
            {
                collected = pending.ToArray();
                pending.Clear();
                collecting = false;
            }

            if (disposed || collected.Length == 0)
            {
                return;
            }

            try
            {
                var tenant = permissionScope?.PermissionPrefix;
                var concerning = collected.Where(c => c.Concerns(tenant, hierarchy)).ToArray();
                if (concerning.Length == 0)
                {
                    return;
                }

                await HandleAsync(concerning);
                if (!disposed)
                {
                    StateHasChanged();
                }
            }
            catch (ObjectDisposedException ex)
            {
                // the circuit was torn down between the change and this reaction
                Logger?.LogDebug(ex, "Skipped a module data reaction: the circuit was torn down.");
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "Reacting to module data changes of {Modules} failed.", string.Join(", ", collected.Select(c => c.ModuleUrl).Distinct()));
            }
        }

        /// <inheritdoc />
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (ChildContent != null)
            {
                builder.AddContent(0, ChildContent);
            }
        }

        /// <inheritdoc />
        public virtual void Dispose()
        {
            disposed = true;
            if (notifier != null)
            {
                notifier.Changed -= OnModuleDataChanged;
            }
        }
    }
}
